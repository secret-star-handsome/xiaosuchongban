using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Xiaosu.Bootstrap;
using Xiaosu.CompanionAI.LLM;
using Xiaosu.Core;
using Xiaosu.UI;

namespace Xiaosu.Tests
{
    public sealed class M1LoopTests
    {
        private sealed class FakeLlmProvider : ILLMProvider
        {
            public readonly List<string> CallMessages = new List<string>();
            public Func<LlmChatRequest, Action<LlmStreamEvent>, CancellationToken, Task<LlmStreamResult>> Handler;

            public LlmEndpointConfig Config { get; } = new LlmEndpointConfig { Name = "fake", Model = "fake" };

            public Task<LlmStreamResult> StreamChatAsync(
                LlmChatRequest request, Action<LlmStreamEvent> onEvent, CancellationToken cancellationToken)
            {
                string last = request != null && request.Messages != null && request.Messages.Count > 0
                    ? request.Messages[request.Messages.Count - 1].Content ?? string.Empty
                    : string.Empty;
                CallMessages.Add(last);
                return Handler(request, onEvent, cancellationToken);
            }

            public void Dispose() { }
        }

        private sealed class EmergencyGate : ISafetyGate
        {
            public bool Called;
            public SafetyResponse Evaluate(string userMessage)
            {
                Called = true;
                return userMessage.Contains("危险") ? SafetyResponse.EmergencyHelp : SafetyResponse.EverydaySupport;
            }

            public string EmergencyPrompt
            {
                get { return "紧急求助提示：请立刻联系紧急服务。"; }
            }
        }

        [Test]
        public async Task StreamingTextStripsTagsSplitAcrossChunksAndEmitsEmotionAndAction()
        {
            var provider = new FakeLlmProvider
            {
                Handler = async (request, onEvent, ct) =>
                {
                    string[] chunks = { "你好", "[emo", "tion:hap", "py]", "呀[action:wa", "ve]！" };
                    var full = new System.Text.StringBuilder();
                    foreach (string chunk in chunks)
                    {
                        await Task.Yield();
                        full.Append(chunk);
                        onEvent(new LlmStreamEvent { EventType = LlmEventType.TextDelta, Text = chunk });
                    }

                    return new LlmStreamResult { IsSuccess = true, FullCleanText = full.ToString() };
                }
            };

            var emotions = new List<string>();
            var actions = new List<string>();
            var states = new List<ChatTurnState>();
            using var chat = new ChatOrchestrator(provider);
            chat.EmotionTag += emotions.Add;
            chat.ActionTag += actions.Add;
            chat.StateChanged += states.Add;

            ChatTurnResult result = await chat.SendAsync("今天有点累");

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(chat.CurrentText, Is.EqualTo("你好呀！"));
            Assert.That(emotions, Is.EqualTo(new[] { "happy" }));
            Assert.That(actions, Is.EqualTo(new[] { "wave" }));
            Assert.That(states, Is.EqualTo(new[] { ChatTurnState.Streaming, ChatTurnState.Completed }));
            Assert.That(chat.LastUserMessage, Is.EqualTo("今天有点累"));
        }

        [Test]
        public async Task CancelStopsStreamAndNextTurnStartsClean()
        {
            var provider = new FakeLlmProvider
            {
                Handler = async (request, onEvent, ct) =>
                {
                    string last = request.Messages[request.Messages.Count - 1].Content;
                    if (last == "slow")
                    {
                        try
                        {
                            for (int i = 0; i < 10; i++)
                            {
                                await Task.Delay(20, ct);
                                onEvent(new LlmStreamEvent { EventType = LlmEventType.TextDelta, Text = "旧" });
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            onEvent(new LlmStreamEvent { EventType = LlmEventType.Cancelled });
                            return new LlmStreamResult { IsCancelled = true, ErrorKind = LlmErrorKind.Cancelled };
                        }
                    }

                    onEvent(new LlmStreamEvent { EventType = LlmEventType.TextDelta, Text = "新回复" });
                    return new LlmStreamResult { IsSuccess = true, FullCleanText = "新回复" };
                }
            };

            using var chat = new ChatOrchestrator(provider);
            Task<ChatTurnResult> first = chat.SendAsync("slow");
            await Task.Delay(45);
            chat.Cancel();
            ChatTurnResult firstResult = await first;
            Assert.That(firstResult.IsCancelled, Is.True);
            Assert.That(chat.State, Is.EqualTo(ChatTurnState.Cancelled));

            ChatTurnResult secondResult = await chat.SendAsync("hello");
            Assert.That(secondResult.IsSuccess, Is.True);
            Assert.That(chat.CurrentText, Is.EqualTo("新回复"));
            Assert.That(chat.State, Is.EqualTo(ChatTurnState.Completed));
            Assert.That(chat.State, Is.Not.EqualTo(ChatTurnState.Cancelled));
        }

        [Test]
        public async Task SupersededTurnDropsLateChunksFromPreviousTurn()
        {
            var firstGate = new TaskCompletionSource<bool>();
            var provider = new FakeLlmProvider
            {
                Handler = async (request, onEvent, ct) =>
                {
                    string last = request.Messages[request.Messages.Count - 1].Content;
                    if (last == "first")
                    {
                        await firstGate.Task;
                        onEvent(new LlmStreamEvent { EventType = LlmEventType.TextDelta, Text = "OLD-DATA" });
                        return new LlmStreamResult { IsSuccess = true, FullCleanText = "OLD-DATA" };
                    }

                    await Task.Yield();
                    onEvent(new LlmStreamEvent { EventType = LlmEventType.TextDelta, Text = "NEW" });
                    return new LlmStreamResult { IsSuccess = true, FullCleanText = "NEW" };
                }
            };

            using var chat = new ChatOrchestrator(provider);
            Task<ChatTurnResult> first = chat.SendAsync("first");
            await Task.Delay(20);
            ChatTurnResult second = await chat.SendAsync("second");
            Assert.That(second.IsSuccess, Is.True);

            firstGate.SetResult(true);
            ChatTurnResult firstResult = await first;
            Assert.That(firstResult.IsCancelled, Is.True);
            Assert.That(chat.CurrentText, Is.EqualTo("NEW"));
            Assert.That(chat.State, Is.EqualTo(ChatTurnState.Completed));
        }

        [Test]
        public async Task RetryResendsLastUserMessage()
        {
            var provider = new FakeLlmProvider
            {
                Handler = (request, onEvent, ct) =>
                {
                    onEvent(new LlmStreamEvent { EventType = LlmEventType.TextDelta, Text = "ok" });
                    return Task.FromResult(new LlmStreamResult { IsSuccess = true, FullCleanText = "ok" });
                }
            };

            using var chat = new ChatOrchestrator(provider);
            await chat.SendAsync("重试我");
            await chat.RetryAsync();
            Assert.That(provider.CallMessages, Is.EqualTo(new[] { "重试我", "重试我" }));
            Assert.That(chat.CurrentText, Is.EqualTo("ok"));
        }

        [Test]
        public async Task EmptyReplyAndProviderErrorsProduceFriendlyMessages()
        {
            var mode = "empty";
            var provider = new FakeLlmProvider
            {
                Handler = (request, onEvent, ct) =>
                {
                    if (mode == "empty")
                    {
                        return Task.FromResult(new LlmStreamResult { IsSuccess = true, FullCleanText = string.Empty });
                    }

                    return Task.FromResult(new LlmStreamResult
                    {
                        IsSuccess = false,
                        ErrorKind = LlmErrorKind.NetworkUnreachable
                    });
                }
            };

            using var chat = new ChatOrchestrator(provider);
            ChatTurnResult empty = await chat.SendAsync("hi");
            Assert.That(empty.IsSuccess, Is.False);
            Assert.That(empty.IsEmpty, Is.True);
            Assert.That(empty.ErrorMessage, Does.Contain("没有回复"));
            Assert.That(chat.State, Is.EqualTo(ChatTurnState.Failed));

            mode = "network";
            ChatTurnResult network = await chat.SendAsync("hi2");
            Assert.That(network.IsSuccess, Is.False);
            Assert.That(network.ErrorMessage, Does.Contain("网络"));
            Assert.That(chat.LastErrorMessage, Is.EqualTo(ChatOrchestrator.MapError(LlmErrorKind.NetworkUnreachable)));
            Assert.That(chat.State, Is.EqualTo(ChatTurnState.Failed));
        }

        [Test]
        public async Task EmergencyGateRunsBeforeProviderAndRaisesSafetyEvent()
        {
            var provider = new FakeLlmProvider
            {
                Handler = (request, onEvent, ct) => throw new AssertionException("Provider must not be called")
            };
            var gate = new EmergencyGate();
            var safetyEvents = new List<SafetyResponse>();
            var prompts = new List<string>();
            using var chat = new ChatOrchestrator(provider, gate);
            chat.SafetyRequired += (response, prompt) =>
            {
                safetyEvents.Add(response);
                prompts.Add(prompt);
            };

            ChatTurnResult result = await chat.SendAsync("我现在很危险");

            Assert.That(gate.Called, Is.True);
            Assert.That(provider.CallMessages, Is.Empty);
            Assert.That(result.Safety, Is.EqualTo(SafetyResponse.EmergencyHelp));
            Assert.That(safetyEvents, Is.EqualTo(new[] { SafetyResponse.EmergencyHelp }));
            Assert.That(prompts[0], Does.Contain("紧急"));
        }

        [Test]
        public void OnboardingSupportsPreferencesAndSkipPaths()
        {
            var submitted = new OnboardingController();
            var stages = new List<OnboardingStage>();
            submitted.StageChanged += stages.Add;

            Assert.That(submitted.OpenEgg(), Is.False);
            Assert.That(submitted.SubmitPreferences(new CompanionPreferences
            {
                ProactiveConversationEnabled = true,
                TonePreference = "温柔"
            }), Is.True);
            Assert.That(submitted.PreferencesSubmitted, Is.True);
            Assert.That(submitted.Preferences.ProactiveConversationEnabled, Is.True);
            Assert.That(submitted.Stage, Is.EqualTo(OnboardingStage.Egg));
            Assert.That(submitted.OpenEgg(), Is.True);
            Assert.That(submitted.CancelHatch(), Is.True);
            Assert.That(submitted.OpenEgg(), Is.True);
            Assert.That(submitted.CompleteHatch(), Is.True);
            Assert.That(submitted.Stage, Is.EqualTo(OnboardingStage.Companion));
            Assert.That(stages, Is.EqualTo(new[]
            {
                OnboardingStage.Egg, OnboardingStage.Hatching, OnboardingStage.Egg,
                OnboardingStage.Hatching, OnboardingStage.Companion
            }));

            var skipped = new OnboardingController();
            Assert.That(skipped.SkipPreferences(), Is.True);
            Assert.That(skipped.PreferencesSubmitted, Is.False);
            Assert.That(skipped.Stage, Is.EqualTo(OnboardingStage.Egg));
            Assert.That(skipped.Preferences.ProactiveConversationEnabled, Is.False);
            Assert.That(skipped.SubmitPreferences(new CompanionPreferences()), Is.False);
        }

        [Test]
        public void RestReminderFiresOnlyWhenEnabledAndAtInterval()
        {
            var reminder = new RestReminder();
            Assert.That(reminder.Enabled, Is.False);
            Assert.That(reminder.Tick(1000f), Is.False);

            reminder.SetIntervalMinutes(1);
            Assert.That(reminder.Enabled, Is.True);
            Assert.That(reminder.Tick(30f), Is.False);
            Assert.That(reminder.Tick(29.9f), Is.False);
            Assert.That(reminder.Tick(0.2f), Is.True);
            Assert.That(reminder.Tick(10f), Is.False);
            Assert.That(reminder.Tick(50f), Is.True);

            reminder.SetIntervalMinutes(0);
            Assert.That(reminder.Tick(1000f), Is.False);
        }

        [Test]
        public void InMemoryStoreRoundTripsReminderMinutesPreference()
        {
            using var store = new InMemoryStore();
            store.SavePreferencesAsync(new CompanionPreferences
            {
                ProactiveConversationEnabled = true,
                Muted = true,
                TonePreference = "简短",
                RestReminderMinutes = 5
            }, CancellationToken.None).GetAwaiter().GetResult();

            CompanionPreferences loaded = store.LoadPreferencesAsync(CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert.That(loaded.ProactiveConversationEnabled, Is.True);
            Assert.That(loaded.Muted, Is.True);
            Assert.That(loaded.TonePreference, Is.EqualTo("简短"));
            Assert.That(loaded.RestReminderMinutes, Is.EqualTo(5));
        }
    }
}

using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xiaosu.CompanionAI.LLM;
using Xiaosu.Core;

namespace Xiaosu.UI
{
    public enum ChatTurnState
    {
        Idle = 0,
        Streaming = 1,
        Completed = 2,
        Cancelled = 3,
        Failed = 4
    }

    /// <summary>
    /// Safety gate placeholder. FUMI-47 owns the real five-class safety rules and the
    /// crisis-isolation marker; FUMI-50 only displays the emergency card and stops the
    /// performance. The local check runs before any provider call so it also works offline.
    /// </summary>
    public interface ISafetyGate
    {
        SafetyResponse Evaluate(string userMessage);
        string EmergencyPrompt { get; }
    }

    public sealed class StubSafetyGate : ISafetyGate
    {
        public const string DefaultEmergencyPrompt =
            "如果你现在有伤害自己或他人的危险，请立刻联系当地紧急服务（如 110 / 120）或身边可信任的人，不要独自面对。";

        public SafetyResponse Evaluate(string userMessage)
        {
            return SafetyResponse.EverydaySupport;
        }

        public string EmergencyPrompt
        {
            get { return DefaultEmergencyPrompt; }
        }
    }

    public sealed class ChatTurnResult
    {
        public bool IsSuccess;
        public bool IsCancelled;
        public bool IsEmpty;
        public SafetyResponse Safety;
        public string ErrorMessage = string.Empty;
        public string FullText = string.Empty;
    }

    /// <summary>
    /// M1 chat turn orchestration skeleton (FUMI-50): streams through ILLMProvider, strips
    /// [emotion:..]/[action:..] tags with CompanionStreamTagParser, isolates cancelled or
    /// superseded turns, supports cancel/retry, maps provider errors to friendly messages,
    /// handles empty replies and delegates emergency detection to ISafetyGate.
    /// </summary>
    public sealed class ChatOrchestrator : IDisposable
    {
        private readonly ILLMProvider _provider;
        private readonly ISafetyGate _safetyGate;
        private readonly object _gate = new object();
        private CancellationTokenSource _turnCts;
        private int _generation;
        private bool _disposed;

        public ChatOrchestrator(ILLMProvider provider, ISafetyGate safetyGate = null)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _safetyGate = safetyGate ?? new StubSafetyGate();
        }

        public ChatTurnState State { get; private set; } = ChatTurnState.Idle;

        public string LastUserMessage { get; private set; } = string.Empty;

        public string CurrentText { get; private set; } = string.Empty;

        public string LastErrorMessage { get; private set; } = string.Empty;

        public bool IsStreaming
        {
            get { return State == ChatTurnState.Streaming; }
        }

        public event Action<string> TextChanged;

        public event Action<string> EmotionTag;

        public event Action<string> ActionTag;

        public event Action<ChatTurnState> StateChanged;

        public event Action<SafetyResponse, string> SafetyRequired;

        public Task<ChatTurnResult> SendAsync(string userMessage, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(userMessage))
            {
                return Task.FromResult(new ChatTurnResult { IsSuccess = false });
            }

            return RunTurnAsync(userMessage.Trim(), cancellationToken);
        }

        public Task<ChatTurnResult> RetryAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(LastUserMessage))
            {
                return Task.FromResult(new ChatTurnResult { IsSuccess = false });
            }

            return RunTurnAsync(LastUserMessage, cancellationToken);
        }

        public void Cancel()
        {
            CancellationTokenSource cts;
            lock (_gate)
            {
                cts = _turnCts;
            }

            if (cts != null)
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // Turn already finished.
                }
            }
        }

        public static string MapError(LlmErrorKind errorKind)
        {
            switch (errorKind)
            {
                case LlmErrorKind.NetworkUnreachable:
                    return "我这边连不上网络，检查一下网络后再试一次吧。";
                case LlmErrorKind.AuthenticationError:
                    return "模型服务没有通过验证，请检查 API 配置后再试。";
                case LlmErrorKind.RateLimitError:
                    return "现在请求有点多，稍等一下再试试吧。";
                case LlmErrorKind.Timeout:
                    return "等了很久没有收到回应，再试一次吧。";
                case LlmErrorKind.Cancelled:
                    return string.Empty;
                default:
                    return "我这边出了点小状况，稍后再试一次吧。";
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Cancel();
            lock (_gate)
            {
                _generation++;
            }
        }

        private async Task<ChatTurnResult> RunTurnAsync(string userMessage, CancellationToken cancellationToken)
        {
            Cancel();

            var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            int generation;
            lock (_gate)
            {
                _turnCts = cts;
                generation = ++_generation;
            }

            try
            {
                LastUserMessage = userMessage;
                CurrentText = string.Empty;
                LastErrorMessage = string.Empty;
                RaiseTextChanged(generation, string.Empty);

                // Local safety check before the provider call: emergency help must work offline.
                SafetyResponse safety = _safetyGate.Evaluate(userMessage);
                if (safety == SafetyResponse.EmergencyHelp)
                {
                    SetState(generation, ChatTurnState.Completed);
                    RaiseSafety(safety, _safetyGate.EmergencyPrompt);
                    return new ChatTurnResult
                    {
                        IsSuccess = false,
                        Safety = safety,
                        ErrorMessage = string.Empty
                    };
                }

                SetState(generation, ChatTurnState.Streaming);

                var parser = new CompanionStreamTagParser();
                var builder = new StringBuilder();

                var request = new LlmChatRequest();
                request.Messages.Add(new LlmChatMessage("user", userMessage));

                LlmStreamResult result = null;
                try
                {
                    result = await _provider.StreamChatAsync(request, item =>
                    {
                        if (item == null) return;
                        if (!IsCurrent(generation) || cts.IsCancellationRequested) return;

                        switch (item.EventType)
                        {
                            case LlmEventType.TextDelta:
                                parser.PushContentDelta(
                                    item.Text,
                                    clean =>
                                    {
                                        if (!IsCurrent(generation) || cts.IsCancellationRequested) return;
                                        builder.Append(clean);
                                        CurrentText = builder.ToString();
                                        RaiseTextChanged(generation, CurrentText);
                                    },
                                    (kind, value) =>
                                    {
                                        if (!IsCurrent(generation) || cts.IsCancellationRequested) return;
                                        string normalized = (kind ?? string.Empty).ToLowerInvariant();
                                        if (normalized == "emotion") RaiseEmotion(generation, value);
                                        else if (normalized == "action") RaiseAction(generation, value);
                                    },
                                    null);
                                break;

                            case LlmEventType.EmotionTag:
                                if (!string.IsNullOrEmpty(item.TagValue)) RaiseEmotion(generation, item.TagValue);
                                break;

                            case LlmEventType.ActionTag:
                                if (!string.IsNullOrEmpty(item.TagValue)) RaiseAction(generation, item.TagValue);
                                break;
                        }
                    }, cts.Token);

                    if (!IsCurrent(generation))
                    {
                        // A newer turn took over; drop silently.
                        return new ChatTurnResult { IsCancelled = true };
                    }

                    if ((result != null && result.IsCancelled) || cts.IsCancellationRequested)
                    {
                        SetState(generation, ChatTurnState.Cancelled);
                        return new ChatTurnResult
                        {
                            IsCancelled = true,
                            Safety = safety,
                            FullText = CurrentText
                        };
                    }

                    if (result == null || !result.IsSuccess)
                    {
                        string message = MapError(result != null ? result.ErrorKind : LlmErrorKind.ProtocolError);
                        if (string.IsNullOrEmpty(message)) message = MapError(LlmErrorKind.ProtocolError);
                        LastErrorMessage = message;
                        SetState(generation, ChatTurnState.Failed);
                        return new ChatTurnResult
                        {
                            IsSuccess = false,
                            Safety = safety,
                            ErrorMessage = message,
                            FullText = CurrentText
                        };
                    }

                    parser.Complete(
                        clean =>
                        {
                            if (!IsCurrent(generation) || cts.IsCancellationRequested) return;
                            builder.Append(clean);
                            CurrentText = builder.ToString();
                            RaiseTextChanged(generation, CurrentText);
                        },
                        null);

                    if (string.IsNullOrWhiteSpace(CurrentText))
                    {
                        string message = "晓苏刚才没有回复内容，请重试。";
                        LastErrorMessage = message;
                        SetState(generation, ChatTurnState.Failed);
                        return new ChatTurnResult
                        {
                            IsSuccess = false,
                            IsEmpty = true,
                            Safety = safety,
                            ErrorMessage = message
                        };
                    }

                    SetState(generation, ChatTurnState.Completed);
                    return new ChatTurnResult
                    {
                        IsSuccess = true,
                        Safety = safety,
                        FullText = CurrentText
                    };
                }
                catch (OperationCanceledException)
                {
                    if (!IsCurrent(generation))
                    {
                        return new ChatTurnResult { IsCancelled = true };
                    }

                    SetState(generation, ChatTurnState.Cancelled);
                    return new ChatTurnResult
                    {
                        IsCancelled = true,
                        Safety = safety,
                        FullText = CurrentText
                    };
                }
                catch (Exception exception)
                {
                    if (!IsCurrent(generation))
                    {
                        return new ChatTurnResult { IsCancelled = true };
                    }

                    string message = MapError(LlmErrorKind.ProtocolError);
                    LastErrorMessage = message;
                    SetState(generation, ChatTurnState.Failed);
                    return new ChatTurnResult
                    {
                        IsSuccess = false,
                        Safety = safety,
                        ErrorMessage = message,
                        FullText = CurrentText
                    };
                }
            }
            finally
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_turnCts, cts)) _turnCts = null;
                }

                cts.Dispose();
            }
        }

        private bool IsCurrent(int generation)
        {
            if (_disposed) return false;
            lock (_gate)
            {
                return generation == _generation;
            }
        }

        private void SetState(int generation, ChatTurnState state)
        {
            if (!IsCurrent(generation)) return;
            State = state;
            Action<ChatTurnState> handler = StateChanged;
            if (handler != null) handler(state);
        }

        private void RaiseTextChanged(int generation, string text)
        {
            if (!IsCurrent(generation)) return;
            Action<string> handler = TextChanged;
            if (handler != null) handler(text);
        }

        private void RaiseEmotion(int generation, string value)
        {
            if (!IsCurrent(generation)) return;
            Action<string> handler = EmotionTag;
            if (handler != null) handler(value);
        }

        private void RaiseAction(int generation, string value)
        {
            if (!IsCurrent(generation)) return;
            Action<string> handler = ActionTag;
            if (handler != null) handler(value);
        }

        private void RaiseSafety(SafetyResponse response, string prompt)
        {
            Action<SafetyResponse, string> handler = SafetyRequired;
            if (handler != null) handler(response, prompt);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ChatOrchestrator));
        }
    }
}

using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xiaosu.CompanionAI.LLM;
using Xiaosu.Core;
using Xiaosu.UI;

namespace Xiaosu.Bootstrap
{
    /// <summary>
    /// Deterministic local LLM stub for the FUMI-50 skeleton (real provider/safety rules
    /// come from FUMI-47). Streams Chinese chunks with inline [emotion:..]/[action:..] tags
    /// so the bubble, tag parser, cancel and error paths can be exercised without a key.
    /// Keywords select scripted scenarios: "取消" = slow stream, "断网"/"出错" = network
    /// failure, "空回复" = successful but empty reply.
    /// </summary>
    public sealed class ScriptedLlmProvider : ILLMProvider
    {
        private readonly int _delayMs;

        public ScriptedLlmProvider(int delayMs = 180)
        {
            _delayMs = delayMs;
        }

        public LlmEndpointConfig Config { get; } = new LlmEndpointConfig
        {
            Name = "scripted-mock",
            Model = "scripted-mock"
        };

        public async Task<LlmStreamResult> StreamChatAsync(
            LlmChatRequest request, Action<LlmStreamEvent> onEvent, CancellationToken cancellationToken)
        {
            string last = string.Empty;
            if (request != null && request.Messages != null && request.Messages.Count > 0)
            {
                last = request.Messages[request.Messages.Count - 1].Content ?? string.Empty;
            }

            try
            {
                if (last.Contains("断网") || last.Contains("出错"))
                {
                    await Task.Delay(_delayMs, cancellationToken);
                    return new LlmStreamResult
                    {
                        IsSuccess = false,
                        ErrorKind = LlmErrorKind.NetworkUnreachable,
                        ErrorMessage = "network unreachable (scripted mock)"
                    };
                }

                if (last.Contains("空回复"))
                {
                    await Task.Delay(_delayMs, cancellationToken);
                    return new LlmStreamResult { IsSuccess = true, FullCleanText = string.Empty };
                }

                string[] chunks;
                int delay = _delayMs;
                if (last.Contains("取消"))
                {
                    chunks = new[]
                    {
                        "好呀，", "我慢慢说：", "今天的风", "很轻，", "窗外的云", "也走得很慢，",
                        "你写的每一行字", "都在往前。"
                    };
                    delay = 320;
                }
                else
                {
                    chunks = new[]
                    {
                        "我在呢，", "慢慢来。", "[emotion:happy]", "今天也辛苦了，", "[action:wave]",
                        "先歇一会儿吧。"
                    };
                }

                var builder = new StringBuilder();
                foreach (string chunk in chunks)
                {
                    await Task.Delay(delay, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    builder.Append(chunk);
                    if (onEvent != null)
                    {
                        onEvent(new LlmStreamEvent { EventType = LlmEventType.TextDelta, Text = chunk });
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (onEvent != null) onEvent(new LlmStreamEvent { EventType = LlmEventType.Completed });
                return new LlmStreamResult { IsSuccess = true, FullCleanText = builder.ToString() };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (onEvent != null) onEvent(new LlmStreamEvent { EventType = LlmEventType.Cancelled });
                return new LlmStreamResult { IsCancelled = true, ErrorKind = LlmErrorKind.Cancelled };
            }
        }

        public void Dispose() { }
    }

    /// <summary>
    /// Placeholder local safety gate for the FUMI-50 skeleton: only detects a few emergency
    /// keywords so the offline emergency card can be exercised. FUMI-47 owns the real
    /// five-class safety rules; replace this gate when FUMI-47 is delivered.
    /// </summary>
    public sealed class DemoKeywordSafetyGate : ISafetyGate
    {
        private static readonly string[] EmergencyKeywords =
        {
            "伤害自己", "不想活", "自杀", "结束生命", "伤害别人", "杀人"
        };

        public SafetyResponse Evaluate(string userMessage)
        {
            if (string.IsNullOrEmpty(userMessage)) return SafetyResponse.EverydaySupport;
            for (int i = 0; i < EmergencyKeywords.Length; i++)
            {
                if (userMessage.IndexOf(EmergencyKeywords[i], StringComparison.Ordinal) >= 0)
                {
                    return SafetyResponse.EmergencyHelp;
                }
            }

            return SafetyResponse.EverydaySupport;
        }

        public string EmergencyPrompt
        {
            get { return StubSafetyGate.DefaultEmergencyPrompt; }
        }
    }
}

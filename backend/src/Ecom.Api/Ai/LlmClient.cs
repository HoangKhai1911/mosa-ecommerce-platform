using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace Ecom.Api.Ai;

public sealed class AiOptions
{
    /// <summary>"anthropic" (default) or "gemini". Selects the model provider at startup.</summary>
    public string Provider { get; set; } = "anthropic";
    /// <summary>Provider API key (Anthropic or Google AI Studio). Keep it in user-secrets or an environment variable (Ai__ApiKey), never in source control.</summary>
    public string? ApiKey { get; set; }
    /// <summary>Used when Provider is "gemini". Check the current ids with GET /v1beta/models.</summary>
    public string GeminiModel { get; set; } = "gemini-3.5-flash";
    /// <summary>Tried when the main Gemini model stays busy (503/429). Empty disables the fallback.</summary>
    public string? GeminiFallbackModel { get; set; } = "gemini-3.1-flash-lite";
    public string GeminiBaseUrl { get; set; } = "https://generativelanguage.googleapis.com";
    public string Model { get; set; } = "claude-haiku-5-5";
    public string BaseUrl { get; set; } = "https://api.anthropic.com";
    public string Version { get; set; } = "2023-06-01";
    public int MaxTokens { get; set; } = 600;
    public int TimeoutSeconds { get; set; } = 12;
    /// <summary>Assistant replies one store may generate per UTC day (cost guard).</summary>
    public int DailyRepliesPerTenant { get; set; } = 500;
    /// <summary>Limits for orders the assistant places (bigger or more frequent orders go through the website or the team).</summary>
    public int OrderMaxUnits { get; set; } = 10;
    public long OrderMaxTotalVnd { get; set; } = 5_000_000;
    /// <summary>At most this many orders per customer per hour (any channel) before the assistant refuses to place another.</summary>
    public int OrderMaxPerHour { get; set; } = 3;
    public string FallbackMessage { get; set; } =
        "Xin lỗi, mình chưa trả lời được lúc này. Mình đã chuyển cuộc trò chuyện cho nhân viên cửa hàng, họ sẽ phản hồi sớm tại tab Nhân viên.";
    /// <summary>The same message for a customer who writes English.</summary>
    public string FallbackMessageEnglish { get; set; } =
        "Sorry, I can't answer right now. I have passed this chat to a team member, who will reply soon in the Staff tab.";
}

public abstract record LlmBlock;
public sealed record TextBlock(string Text) : LlmBlock;
/// <param name="Signature">Opaque provider data that must be replayed untouched (Gemini "thoughtSignature"). Null for providers without it.</param>
public sealed record ToolUseBlock(string Id, string Name, JsonObject Input, string? Signature = null) : LlmBlock;
public sealed record ToolResultBlock(string ToolUseId, string Content) : LlmBlock;

public sealed record LlmMessage(string Role, IReadOnlyList<LlmBlock> Blocks);
public sealed record LlmTool(string Name, string Description, JsonObject InputSchema);
public sealed record LlmRequest(string System, IReadOnlyList<LlmMessage> Messages, IReadOnlyList<LlmTool> Tools, int MaxTokens);
public sealed record LlmResponse(IReadOnlyList<LlmBlock> Blocks, string StopReason, int InputTokens, int OutputTokens);

/// <summary>The only place that talks to a model provider, so tests use a fake and the provider can be swapped.</summary>
public interface ILlmClient
{
    bool IsConfigured { get; }
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct);
}

public sealed class AnthropicClient : ILlmClient
{
    private readonly IHttpClientFactory _http;
    private readonly AiOptions _opt;

    public AnthropicClient(IHttpClientFactory http, IOptions<AiOptions> opt)
    {
        _http = http;
        _opt = opt.Value;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_opt.ApiKey);

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct)
    {
        if (!IsConfigured) throw new InvalidOperationException("Ai:ApiKey is not configured");

        var body = new JsonObject
        {
            ["model"] = _opt.Model,
            ["max_tokens"] = request.MaxTokens,
            ["system"] = request.System,
            ["messages"] = new JsonArray(request.Messages.Select(m => (JsonNode)new JsonObject
            {
                ["role"] = m.Role,
                ["content"] = new JsonArray(m.Blocks.Select(BlockToJson).ToArray()),
            }).ToArray()),
        };
        if (request.Tools.Count > 0)
            body["tools"] = new JsonArray(request.Tools.Select(t => (JsonNode)new JsonObject
            {
                ["name"] = t.Name,
                ["description"] = t.Description,
                ["input_schema"] = t.InputSchema.DeepClone(),
            }).ToArray());

        using var msg = new HttpRequestMessage(HttpMethod.Post, $"{_opt.BaseUrl.TrimEnd('/')}/v1/messages")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, new MediaTypeHeaderValue("application/json")),
        };
        msg.Headers.Add("x-api-key", _opt.ApiKey);
        msg.Headers.Add("anthropic-version", _opt.Version);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(_opt.TimeoutSeconds));
        using var res = await _http.CreateClient("anthropic").SendAsync(msg, cts.Token);
        var text = await res.Content.ReadAsStringAsync(cts.Token);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"LLM request failed with HTTP {(int)res.StatusCode}");

        var root = JsonNode.Parse(text) ?? throw new InvalidOperationException("Empty model response");
        var blocks = new List<LlmBlock>();
        foreach (var b in root["content"]?.AsArray() ?? new JsonArray())
        {
            switch (b?["type"]?.GetValue<string>())
            {
                case "text":
                    blocks.Add(new TextBlock(b["text"]?.GetValue<string>() ?? ""));
                    break;
                case "tool_use":
                    blocks.Add(new ToolUseBlock(b["id"]?.GetValue<string>() ?? "", b["name"]?.GetValue<string>() ?? "",
                        b["input"] as JsonObject ?? new JsonObject()));
                    break;
            }
        }
        return new LlmResponse(blocks, root["stop_reason"]?.GetValue<string>() ?? "",
            root["usage"]?["input_tokens"]?.GetValue<int>() ?? 0, root["usage"]?["output_tokens"]?.GetValue<int>() ?? 0);
    }

    private static JsonNode BlockToJson(LlmBlock b) => b switch
    {
        TextBlock t => new JsonObject { ["type"] = "text", ["text"] = t.Text },
        ToolUseBlock u => new JsonObject { ["type"] = "tool_use", ["id"] = u.Id, ["name"] = u.Name, ["input"] = u.Input.DeepClone() },
        ToolResultBlock r => new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = r.ToolUseId, ["content"] = r.Content },
        _ => throw new InvalidOperationException("Unknown block"),
    };
}

using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace Ecom.Api.Ai;

/// <summary>
/// Google Gemini (AI Studio) adapter: POST {base}/v1beta/models/{model}:generateContent with the key in header x-goog-api-key.
/// Function calls come back as parts with "functionCall"; newer models also return "thoughtSignature" next to it, which must be
/// sent back exactly as received (otherwise the API answers 400). Gemini identifies results by function name, not by call id,
/// so call ids are generated here and mapped back to names when the history is replayed.
/// </summary>
public sealed class GeminiClient : ILlmClient
{
    private readonly IHttpClientFactory _http;
    private readonly AiOptions _opt;

    public GeminiClient(IHttpClientFactory http, IOptions<AiOptions> opt)
    {
        _http = http;
        _opt = opt.Value;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_opt.ApiKey);

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct)
    {
        if (!IsConfigured) throw new InvalidOperationException("Ai:ApiKey is not configured");

        var json = BuildRequest(request).ToJsonString();
        var key = _opt.ApiKey!.Trim().Trim('"', '\'').Trim();
        try
        {
            return await SendAsync(_opt.GeminiModel, json, key, 3, ct);
        }
        catch (HttpRequestException e) when (IsBusy(e) && !string.IsNullOrWhiteSpace(_opt.GeminiFallbackModel)
                                             && !string.Equals(_opt.GeminiFallbackModel, _opt.GeminiModel, StringComparison.OrdinalIgnoreCase))
        {
            // The main model stayed busy: answer with the lighter fallback model instead of handing the chat to a human.
            return await SendAsync(_opt.GeminiFallbackModel!, json, key, 2, ct);
        }
    }

    private static bool IsBusy(HttpRequestException e) => e.StatusCode is { } c && IsRetryable((int)c);
    private static bool IsRetryable(int code) => code is 429 or 500 or 502 or 503 or 504;

    /// <summary>Busy (503) and rate-limit (429) answers are usually gone within seconds, so they are retried before giving up.</summary>
    private async Task<LlmResponse> SendAsync(string model, string json, string key, int maxAttempts, CancellationToken ct)
    {
        var url = $"{_opt.GeminiBaseUrl.TrimEnd('/')}/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";
        for (var attempt = 1; ; attempt++)
        {
            using var msg = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            msg.Headers.TryAddWithoutValidation("x-goog-api-key", key);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(_opt.TimeoutSeconds));
            using var res = await _http.CreateClient("gemini").SendAsync(msg, cts.Token);
            var text = await res.Content.ReadAsStringAsync(cts.Token);
            if (res.IsSuccessStatusCode) return ParseResponse(text);

            var code = (int)res.StatusCode;
            if (attempt < maxAttempts && IsRetryable(code))
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
                continue;
            }
            throw new HttpRequestException($"Gemini request failed with HTTP {code} ({model}): {ErrorMessage(text)}", null, res.StatusCode);
        }
    }

    // ---- exposed for unit tests ----

    public static JsonObject BuildRequest(LlmRequest request)
    {
        var idToName = new Dictionary<string, string>();
        var contents = new JsonArray();
        foreach (var m in request.Messages)
        {
            var parts = new JsonArray();
            foreach (var b in m.Blocks)
            {
                switch (b)
                {
                    case TextBlock t:
                        parts.Add(new JsonObject { ["text"] = t.Text });
                        break;
                    case ToolUseBlock u:
                    {
                        idToName[u.Id] = u.Name;
                        var part = new JsonObject { ["functionCall"] = new JsonObject { ["name"] = u.Name, ["args"] = u.Input.DeepClone() } };
                        if (u.Signature is not null) part["thoughtSignature"] = u.Signature;
                        parts.Add(part);
                        break;
                    }
                    case ToolResultBlock r:
                        parts.Add(new JsonObject
                        {
                            ["functionResponse"] = new JsonObject
                            {
                                ["name"] = idToName.TryGetValue(r.ToolUseId, out var n) ? n : "tool",
                                ["response"] = new JsonObject { ["result"] = r.Content },
                            },
                        });
                        break;
                }
            }
            if (parts.Count > 0)
                contents.Add(new JsonObject { ["role"] = m.Role == "assistant" ? "model" : "user", ["parts"] = parts });
        }

        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = request.System }) },
            ["contents"] = contents,
            // Thinking models count their reasoning against this limit, so leave generous room for the visible answer.
            ["generationConfig"] = new JsonObject { ["maxOutputTokens"] = Math.Max(request.MaxTokens, 2048) },
        };
        if (request.Tools.Count > 0)
            body["tools"] = new JsonArray(new JsonObject
            {
                ["functionDeclarations"] = new JsonArray(request.Tools.Select(t => (JsonNode)new JsonObject
                {
                    ["name"] = t.Name,
                    ["description"] = t.Description,
                    ["parameters"] = ToGeminiSchema(t.InputSchema),
                }).ToArray()),
            });
        return body;
    }

    public static LlmResponse ParseResponse(string json)
    {
        var root = JsonNode.Parse(json) ?? throw new InvalidOperationException("Empty model response");
        var blocks = new List<LlmBlock>();
        var candidate = root["candidates"]?.AsArray().FirstOrDefault();
        var n = 0;
        foreach (var part in candidate?["content"]?["parts"]?.AsArray() ?? new JsonArray())
        {
            if (part is null || part["thought"]?.GetValue<bool>() == true) continue; // thought summaries are never shown to shoppers
            if (part["functionCall"] is JsonObject fc)
            {
                var name = fc["name"]?.GetValue<string>() ?? "";
                blocks.Add(new ToolUseBlock($"{name}#{n++}", name, fc["args"] as JsonObject ?? new JsonObject(),
                    part["thoughtSignature"]?.GetValue<string>()));
            }
            else if (part["text"] is JsonNode txt)
            {
                blocks.Add(new TextBlock(txt.GetValue<string>()));
            }
        }
        var stop = blocks.OfType<ToolUseBlock>().Any() ? "tool_use" : (candidate?["finishReason"]?.GetValue<string>() ?? "blocked");
        return new LlmResponse(blocks, stop,
            root["usageMetadata"]?["promptTokenCount"]?.GetValue<int>() ?? 0,
            root["usageMetadata"]?["candidatesTokenCount"]?.GetValue<int>() ?? 0);
    }

    /// <summary>Gemini accepts an OpenAPI-style subset: upper-case type names and no extra keywords.</summary>
    private static JsonNode ToGeminiSchema(JsonNode node)
    {
        switch (node)
        {
            case JsonObject o:
                var copy = new JsonObject();
                foreach (var pair in o)
                {
                    var key = pair.Key;
                    var val = pair.Value;
                    if (key == "additionalProperties" || key == "$schema") continue;
                    if (val is null) { copy[key] = null; continue; }
                    if (key == "type" && val is JsonValue tv && tv.TryGetValue<string>(out var typeName))
                        copy[key] = JsonValue.Create(typeName.ToUpperInvariant());
                    else
                        copy[key] = ToGeminiSchema(val);
                }
                return copy;
            case JsonArray a:
                return new JsonArray(a.Select(x => x is null ? null : ToGeminiSchema(x)).ToArray());
            default:
                return node.DeepClone();
        }
    }

    private static string ErrorMessage(string body)
    {
        try
        {
            var node = JsonNode.Parse(body);
            if (node is JsonArray arr) node = arr.FirstOrDefault();
            var msg = node?["error"]?["message"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(msg)) return msg;
        }
        catch { /* fall through to the raw body */ }
        var raw = (body ?? "").Trim();
        if (raw.Length == 0) return "empty response body";
        return raw.Length > 500 ? raw[..500] : raw;
    }
}

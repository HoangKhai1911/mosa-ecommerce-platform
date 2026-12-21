using System.Text.Json.Nodes;
using Ecom.Api.Ai;
using Xunit;

namespace Ecom.Tests.Unit;

public class GeminiClientTests
{
    [Fact]
    public void Request_maps_roles_tools_results_and_keeps_the_signature()
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["q"] = new JsonObject { ["type"] = "string", ["description"] = "query" } },
            ["required"] = new JsonArray("q"),
            ["additionalProperties"] = false,
        };
        var req = new LlmRequest("be helpful",
            new List<LlmMessage>
            {
                new("user", new LlmBlock[] { new TextBlock("find shirts") }),
                new("assistant", new LlmBlock[] { new ToolUseBlock("search#0", "search", new JsonObject { ["q"] = "shirt" }, "SIG") }),
                new("user", new LlmBlock[] { new ToolResultBlock("search#0", "[1 item]") }),
            },
            new List<LlmTool> { new("search", "Search products", schema) }, 600);

        var body = GeminiClient.BuildRequest(req);

        Assert.Equal("be helpful", body["systemInstruction"]!["parts"]![0]!["text"]!.GetValue<string>());
        var contents = body["contents"]!.AsArray();
        Assert.Equal(new[] { "user", "model", "user" }, contents.Select(c => c!["role"]!.GetValue<string>()).ToArray());
        var call = contents[1]!["parts"]![0]!;
        Assert.Equal("search", call["functionCall"]!["name"]!.GetValue<string>());
        Assert.Equal("SIG", call["thoughtSignature"]!.GetValue<string>());
        Assert.Equal("search", contents[2]!["parts"]![0]!["functionResponse"]!["name"]!.GetValue<string>());

        var decl = body["tools"]![0]!["functionDeclarations"]![0]!;
        Assert.Equal("OBJECT", decl["parameters"]!["type"]!.GetValue<string>());
        Assert.Equal("STRING", decl["parameters"]!["properties"]!["q"]!["type"]!.GetValue<string>());
        Assert.Null(decl["parameters"]!["additionalProperties"]);
        Assert.Equal(schema["type"]!.GetValue<string>(), "object"); // the original schema is not modified
    }

    [Fact]
    public void Response_with_a_function_call_becomes_a_tool_use_and_hides_thought_parts()
    {
        const string json = """
        { "candidates": [ { "finishReason": "STOP", "content": { "role": "model", "parts": [
            { "text": "thinking...", "thought": true },
            { "functionCall": { "name": "search_products", "args": { "query": "shirt" } }, "thoughtSignature": "abc" } ] } } ],
          "usageMetadata": { "promptTokenCount": 11, "candidatesTokenCount": 7 } }
        """;

        var r = GeminiClient.ParseResponse(json);

        var use = Assert.Single(r.Blocks.OfType<ToolUseBlock>());
        Assert.Equal("search_products", use.Name);
        Assert.Equal("shirt", use.Input["query"]!.GetValue<string>());
        Assert.Equal("abc", use.Signature);
        Assert.Empty(r.Blocks.OfType<TextBlock>());
        Assert.Equal("tool_use", r.StopReason);
        Assert.Equal((11, 7), (r.InputTokens, r.OutputTokens));
    }

    [Fact]
    public void Plain_text_answer_and_blocked_prompt_are_handled()
    {
        var ok = GeminiClient.ParseResponse("""{ "candidates": [ { "finishReason": "STOP", "content": { "parts": [ { "text": "Hello" } ] } } ] }""");
        Assert.Equal("Hello", Assert.Single(ok.Blocks.OfType<TextBlock>()).Text);

        var blocked = GeminiClient.ParseResponse("""{ "promptFeedback": { "blockReason": "SAFETY" } }""");
        Assert.Empty(blocked.Blocks);
    }
}

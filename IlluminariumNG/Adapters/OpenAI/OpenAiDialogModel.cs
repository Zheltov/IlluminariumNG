using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using IlluminariumNG.Application;

namespace IlluminariumNG.Adapters.OpenAI;

internal sealed class OpenAiDialogModel(HttpClient client, string? apiKey, string model) : IDialogModel
{
    private const string Placement = """
        {"type":"object","properties":{"height":{"type":["number","null"]},"azimuth":{"type":"number"},"tilt":{"type":"number"},"roll":{"type":"number"}},"required":["height","azimuth","tilt","roll"],"additionalProperties":false}
        """;

    public async Task<DialogReply> ReplyAsync(string instructions, IReadOnlyList<DialogMessage> history, CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(model))
            throw new DialogModelException("Не заданы ключ OpenAI API или имя модели.");

        var input = new JsonArray();
        foreach (var item in history)
        {
            switch (item.Role)
            {
                case "user":
                case "assistant":
                    input.Add(new JsonObject { ["role"] = item.Role, ["content"] = item.Text });
                    break;
                case "raw":
                    input.Add(JsonNode.Parse(item.Raw!.Value.GetRawText()));
                    break;
                case "call":
                    input.Add(new JsonObject
                    {
                        ["type"] = "function_call",
                        ["call_id"] = item.CallId,
                        ["name"] = item.Name,
                        ["arguments"] = item.Text
                    });
                    break;
                case "result":
                    input.Add(new JsonObject
                    {
                        ["type"] = "function_call_output",
                        ["call_id"] = item.CallId,
                        ["output"] = item.Text
                    });
                    break;
                default:
                    throw new InvalidOperationException("Неподдерживаемый элемент диалога.");
            }
        }

        var body = new JsonObject
        {
            ["model"] = model,
            ["instructions"] = instructions,
            ["input"] = input,
            ["tools"] = Tools(),
            ["store"] = false,
            ["parallel_tool_calls"] = false
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request, cancellation);
        if (!response.IsSuccessStatusCode)
            throw new DialogModelException($"Ошибка OpenAI API: HTTP {(int)response.StatusCode}.");
        using var stream = await response.Content.ReadAsStreamAsync(cancellation);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellation);
        var root = document.RootElement;
        if (!root.TryGetProperty("status", out var status) || status.GetString() != "completed" ||
            !root.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Неполный ответ модели.");
        }

        var calls = new List<DialogToolCall>();
        var text = new StringBuilder();
        var raw = new List<JsonElement>();
        var ids = new HashSet<string>();
        foreach (var item in output.EnumerateArray())
        {
            if (!item.TryGetProperty("type", out var typeProperty))
                throw new InvalidDataException("Некорректный ответ модели.");
            var type = typeProperty.GetString();
            if (type == "function_call")
            {
                var id = item.GetProperty("call_id").GetString();
                var name = item.GetProperty("name").GetString();
                var arguments = item.GetProperty("arguments").GetString();
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || arguments is null || !ids.Add(id))
                    throw new InvalidDataException("Некорректный вызов инструмента.");
                calls.Add(new DialogToolCall(id, name, arguments));
            }
            else if (type == "message")
            {
                foreach (var content in item.GetProperty("content").EnumerateArray())
                {
                    var contentType = content.GetProperty("type").GetString();
                    if (contentType == "output_text")
                        text.Append(content.GetProperty("text").GetString());
                    else if (contentType == "refusal")
                        text.Append(content.GetProperty("refusal").GetString());
                }
            }

            raw.Add(item.Clone());
        }

        if (calls.Count == 0 && text.Length == 0)
            throw new InvalidDataException("Ответ модели не содержит сообщения.");
        return new DialogReply(text.ToString(), calls, raw);
    }

    private static JsonArray Tools()
    {
        var placement = JsonNode.Parse(Placement)!;
        var reference = JsonNode.Parse("""
            {"type":"object","properties":{"version":{"type":"string"},"index":{"type":"integer"}},"required":["version","index"],"additionalProperties":false}
            """)!;
        JsonObject Point(string id, JsonNode identity)
        {
            return new()
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    [id] = identity,
                    ["x"] = new JsonObject { ["type"] = "number" },
                    ["y"] = new JsonObject { ["type"] = "number" },
                    ["placement"] = placement.DeepClone()
                },
                ["required"] = new JsonArray(id, "x", "y", "placement"),
                ["additionalProperties"] = false
            };
        }

        JsonObject Function(string name, string description, JsonNode parameters)
        {
            return new()
            {
                ["type"] = "function",
                ["name"] = name,
                ["description"] = description,
                ["strict"] = true,
                ["parameters"] = parameters
            };
        }

        return new JsonArray(
            Function("read_scene", "Получить помещение, экземпляры и маркер версии сцены.", JsonNode.Parse("""
                {"type":"object","properties":{},"required":[],"additionalProperties":false}
                """)!),
            Function("search_models", "Найти модели каталога по названию или производителю.", JsonNode.Parse("""
                {"type":"object","properties":{"query":{"type":"string"}},"required":["query"],"additionalProperties":false}
                """)!),
            Function("apply_luminaires", "Применить один пакет светильников к указанной версии сцены.", new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["version"] = new JsonObject { ["type"] = "string" },
                    ["additions"] = new JsonObject { ["type"] = "array", ["items"] = Point("modelId", new JsonObject { ["type"] = "string" }) },
                    ["updates"] = new JsonObject { ["type"] = "array", ["items"] = Point("reference", reference) }
                },
                ["required"] = new JsonArray("version", "additions", "updates"),
                ["additionalProperties"] = false
            }));
    }
}

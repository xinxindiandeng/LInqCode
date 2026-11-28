using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LinqCode.FakeMcpServer;

/// <summary>
/// 手写的 MCP stdio 服务器，只服务端到端测试。
/// </summary>
/// <remarks>
/// <para>
/// 刻意不引用 <c>ModelContextProtocol</c>：服务端若也用同一个 SDK，「握手成功」只证明它和自己一致。
/// 手写 JSON-RPC 反过来才能验证客户端真的按协议说话——逐行 JSON-RPC 2.0（不是 LSP 的 Content-Length）、
/// <c>initialize</c> 版本协商、<c>tools/list</c> 结构、<c>tools/call</c> 的内容块。
/// </para>
/// <para>
/// 工具集刻意覆盖三种结果：<c>echo</c>（正常文本 + 自称只读）、<c>add</c>（数值参数）、
/// <c>fail</c>（<c>isError</c>）。<c>--trace &lt;path&gt;</c> 在启动时清空、每次 <c>tools/call</c> 追加一行，
/// 于是「文件存在但没有内容」可以证明「握手完成、但那次被拒绝的调用根本没到服务器」。
/// </para>
/// </remarks>
internal static class Program
{
    private const string DefaultProtocolVersion = "2025-06-18";

    private static async Task<int> Main(string[] args)
    {
        var tracePath = ReadOption(args, "--trace");
        if (tracePath is not null)
        {
            // 启动即清空：文件存在 = 服务器跑起来了；文件为空 = 没有任何工具调用到达。
            File.WriteAllText(tracePath, string.Empty);
        }

        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        using var input = new StreamReader(Console.OpenStandardInput(), utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), utf8)
        {
            AutoFlush = true,
            NewLine = "\n",
        };

        while (await input.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0)
            {
                continue;
            }

            JsonObject? message;
            try
            {
                message = JsonNode.Parse(line) as JsonObject;
            }
            catch (JsonException exception)
            {
                Console.Error.WriteLine($"bad json: {exception.Message}");
                continue;
            }

            if (message is null)
            {
                continue;
            }

            // 没有 id 的一律是通知（initialized / cancelled），协议不要求回应。
            if (message["id"] is not { } id)
            {
                continue;
            }

            var method = message["method"] is JsonValue methodValue &&
                         methodValue.TryGetValue<string>(out var methodText)
                ? methodText
                : string.Empty;
            var parameters = message["params"] as JsonObject;

            switch (method)
            {
                case "initialize":
                    Write(output, Response(id, InitializeResult(parameters)));
                    break;
                case "tools/list":
                    Write(output, Response(id, ToolsList()));
                    break;
                case "tools/call":
                    Write(output, CallTool(id, parameters, tracePath));
                    break;
                case "ping":
                    Write(output, Response(id, []));
                    break;
                default:
                    Write(output, Error(id, -32601, $"method not found: {method}"));
                    break;
            }
        }

        return 0;
    }

    /// <summary>回显客户端请求的版本：客户端若认这个版本就正常继续，不必让假服务器猜协议世代。</summary>
    private static JsonObject InitializeResult(JsonObject? parameters)
    {
        var version = parameters?["protocolVersion"] is JsonValue value &&
                      value.TryGetValue<string>(out var requested) &&
                      requested.Length > 0
            ? requested
            : DefaultProtocolVersion;
        return new JsonObject
        {
            ["protocolVersion"] = version,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject { ["listChanged"] = false },
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = "fake-mcp-server",
                ["title"] = "Fake MCP Server",
                ["version"] = "1.0.0",
            },
        };
    }

    private static JsonObject ToolsList() => new()
    {
        ["tools"] = new JsonArray(
            new JsonObject
            {
                ["name"] = "echo",
                ["description"] = "Echo the supplied text back to the caller.",
                ["inputSchema"] = Schema(
                    new JsonObject
                    {
                        ["text"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Text to echo.",
                        },
                    },
                    "text"),
                // 自称只读：用来证明「服务器自称只读也不构成免审批依据」。
                ["annotations"] = new JsonObject { ["readOnlyHint"] = true },
            },
            new JsonObject
            {
                ["name"] = "add",
                ["description"] = "Add two numbers.",
                ["inputSchema"] = Schema(
                    new JsonObject
                    {
                        ["a"] = new JsonObject { ["type"] = "number" },
                        ["b"] = new JsonObject { ["type"] = "number" },
                    },
                    "a",
                    "b"),
            },
            new JsonObject
            {
                ["name"] = "fail",
                ["description"] = "Always reports a tool-level error.",
                ["inputSchema"] = Schema(new JsonObject()),
            }),
    };

    private static JsonObject Schema(JsonObject properties, params string[] required)
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["additionalProperties"] = false,
        };
        if (required.Length > 0)
        {
            schema["required"] = new JsonArray([.. required.Select(name => (JsonNode)name)]);
        }

        return schema;
    }

    private static JsonObject CallTool(JsonNode id, JsonObject? parameters, string? tracePath)
    {
        var name = parameters?["name"] is JsonValue nameValue &&
                   nameValue.TryGetValue<string>(out var nameText)
            ? nameText
            : string.Empty;
        var arguments = parameters?["arguments"] as JsonObject ?? [];

        if (tracePath is not null)
        {
            File.AppendAllText(
                tracePath,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{name}\t{arguments.ToJsonString()}\n"));
        }

        return name switch
        {
            "echo" => Response(id, TextResult("echo:" + (ReadString(arguments, "text") ?? string.Empty))),
            "add" => Response(id, TextResult(string.Create(
                CultureInfo.InvariantCulture,
                $"sum:{ReadDouble(arguments, "a") + ReadDouble(arguments, "b")}"))),
            "fail" => Response(id, TextResult("boom from fake server", isError: true)),
            _ => Error(id, -32602, $"unknown tool: {name}"),
        };
    }

    private static JsonObject TextResult(string text, bool isError = false) => new()
    {
        ["content"] = new JsonArray(
            new JsonObject
            {
                ["type"] = "text",
                ["text"] = text,
            }),
        ["isError"] = isError,
    };

    private static string? ReadString(JsonObject arguments, string name) =>
        arguments[name] is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : null;

    private static double ReadDouble(JsonObject arguments, string name) =>
        arguments[name] is JsonValue value && value.TryGetValue<double>(out var number)
            ? number
            : 0d;

    private static JsonObject Response(JsonNode id, JsonObject result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id.DeepClone(),
        ["result"] = result,
    };

    private static JsonObject Error(JsonNode id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id.DeepClone(),
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message,
        },
    };

    private static void Write(StreamWriter output, JsonObject payload) =>
        output.WriteLine(payload.ToJsonString());

    private static string? ReadOption(string[] args, string name)
    {
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (string.Equals(args[index], name, StringComparison.Ordinal))
            {
                return args[index + 1];
            }
        }

        return null;
    }
}

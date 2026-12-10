using System.Text;
using System.Text.Json;
using StatStudio.Engine;

// StatStudio.Engine — the headless .NET helper that backs the native macOS app.
// Protocol: newline-delimited JSON. One request object per line on stdin, one response
// object per line on stdout. Binary (graph PNGs) travels as base64. The process stays
// alive for the whole session; the Swift EngineClient correlates responses by `id`.

var stdout = Console.Out;

using var input = Console.OpenStandardInput();
var reader = new RequestLineReader(input);
while (true)
{
    string? line;
    try { line = reader.ReadLine(); }
    catch (Exception ex) when (ex is DecoderFallbackException or InvalidDataException)
    {
        stdout.WriteLine(JsonSerializer.Serialize(new EngineResponse { Id = 0, Ok = false, Error = ex.Message }, EngineJson.Options));
        stdout.Flush();
        continue;
    }
    if (line is null) break;
    if (string.IsNullOrWhiteSpace(line)) continue;

    EngineResponse res;
    try
    {
        var req = JsonSerializer.Deserialize<EngineRequest>(line, EngineJson.Options)
                  ?? throw new JsonException("null request");
        res = Dispatcher.Handle(req);
    }
    catch (JsonException ex)
    {
        int id = 0;
        try
        {
            using var document = JsonDocument.Parse(line);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var property in document.RootElement.EnumerateObject())
                    if (property.Name.Equals("id", StringComparison.OrdinalIgnoreCase))
                        id = property.Value.ValueKind == JsonValueKind.Number &&
                             property.Value.TryGetInt32(out var value) ? value : 0;
        }
        catch (JsonException) { /* A truncated request has no recoverable ID. */ }
        res = new EngineResponse { Id = id, Ok = false, Error = "parse error: " + ex.Message };
    }

    stdout.WriteLine(JsonSerializer.Serialize(res, EngineJson.Options));
    stdout.Flush();
}

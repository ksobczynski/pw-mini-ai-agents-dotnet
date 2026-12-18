using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

var http = new HttpClient
{
    BaseAddress = new Uri("http://localhost:11434"),
    Timeout = TimeSpan.FromMinutes(5)
};

// Model kopiuje kształt przykładu, więc musi on mieć obiekt "messages", a nie gołą tablicę.
var example = "{\"messages\": " + File.ReadAllText(Path.Combine(
    app.Environment.ContentRootPath, "Surfaces", "hello.json")) + "}";

var instructions = $"""
    You generate A2UI 1.0 forms.
    Return only a JSON object with a "messages" array.
    Copy the message structure and catalogId from the reference.
    Use only Column, Row, Text, TextField and Button.
    Use surfaceId "hello" and root component id "root".
    All component ids must be unique and references must exist.
    Initialize every TextField binding in the data model.
    Use @path for bindings. Use only text values for inputs.
    Every submit button must emit action.event.name "submitForm"
    with context containing the current input values.
    Include a Text component bound to /result and initialize /result.
    Do not generate HTML, JavaScript, URLs, functions or @call.
    Use labels in the user's language.

    Reference example:
    {example}
    """;

app.MapPost("/api/generate", async (
    GenerateRequest request, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Prompt))
        return Results.BadRequest("Podaj polecenie.");

    try
    {
        using var response = await http.PostAsJsonAsync("/api/chat",
            new
            {
                model = "qwen3:8b",
                stream = false,
                think = false,
                format = "json",
                options = new { temperature = 0 },
                messages = new[]
                {
                    new { role = "system", content = instructions },
                    new { role = "user", content = request.Prompt }
                }
            }, ct);

        if (!response.IsSuccessStatusCode)
            return Results.Problem("Błąd API Ollama.", statusCode: 502);

        var result = await response.Content
            .ReadFromJsonAsync<JsonElement>(cancellationToken: ct);

        var content = result.GetProperty("message")
            .GetProperty("content").GetString();

        if (string.IsNullOrWhiteSpace(content))
            return Results.Problem("Pusta odpowiedź modelu.", statusCode: 502);

        using var document = JsonDocument.Parse(content);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("messages", out var messages) ||
            messages.ValueKind != JsonValueKind.Array ||
            messages.GetArrayLength() == 0)
            return Results.Problem("Oczekiwano tablicy messages.", statusCode: 502);

        return Results.Ok(messages.Clone());
    }
    catch (JsonException)
    {
        return Results.Problem("Niepoprawny JSON modelu.", statusCode: 502);
    }
    catch (HttpRequestException)
    {
        return Results.Problem("Nie można połączyć się z Ollamą.", statusCode: 502);
    }
    catch (TaskCanceledException) when (!ct.IsCancellationRequested)
    {
        return Results.Problem("Przekroczono czas generowania.", statusCode: 504);
    }
});

// Jedna znana akcja demonstracyjna, bez wykonywania realnych operacji.
app.MapPost("/api/action", (JsonElement request) =>
{
    if (request.ValueKind != JsonValueKind.Object ||
        !request.TryGetProperty("action", out var action) ||
        action.ValueKind != JsonValueKind.Object ||
        !action.TryGetProperty("name", out var name) ||
        name.ValueKind != JsonValueKind.String ||
        name.GetString() != "submitForm" ||
        !action.TryGetProperty("surfaceId", out var surfaceId) ||
        surfaceId.ValueKind != JsonValueKind.String ||
        surfaceId.GetString() != "hello" ||
        !action.TryGetProperty("context", out var context) ||
        context.ValueKind != JsonValueKind.Object)
        return Results.BadRequest("Nieobsługiwana akcja.");

    // W laboratorium używamy wyłącznie fikcyjnych danych.
    Console.WriteLine(context.GetRawText());

    return Results.Ok(new[]
    {
        new
        {
            version = "1.0",
            updateDataModel = new
            {
                surfaceId = "hello",
                path = "/result",
                value = "Odebrano dane formularza (tryb demonstracyjny)."
            }
        }
    });
});

app.Run();

record GenerateRequest(string Prompt);
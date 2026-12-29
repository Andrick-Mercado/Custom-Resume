using System.Net;
using System.Text.Json;
using CustomResume.Library.Application;

namespace CustomResume.Library.Infrastructure.GitHub;

/// <summary>Turns GitHub's responses, and failures to reach it, into results with a message for the user.</summary>
internal static class GitHubHttp
{
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    /// <summary>Sends the request and gives the response's body, or null when it has none.</summary>
    public static async Task<Result<T>> SendForResultAsync<T>(
        this HttpClient http, HttpRequestMessage request, TimeProvider time, CancellationToken cancellationToken) where T : class
    {
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode is false)
                return Failure<T>(response, body, time);

            return string.IsNullOrWhiteSpace(body)
                ? Result<T>.Successful(null, HttpStatusResult.SuccessfulRequestWithNoContent)
                : Result<T>.Successful(JsonSerializer.Deserialize<T>(body, Json), HttpStatusResult.SuccessfulRequestWithContent);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException
                                   || (ex is OperationCanceledException && cancellationToken.IsCancellationRequested is false))
        {
            return Result<T>.NotSuccessful(["GitHub cannot be reached. Check your internet connection and try again."],
                HttpStatusResult.ServerError);
        }
        catch (JsonException)
        {
            return Result<T>.NotSuccessful(["GitHub sent an answer that the app does not understand."], HttpStatusResult.ServerError);
        }
    }

    private static Result<T> Failure<T>(HttpResponseMessage response, string body, TimeProvider time)
    {
        if (RateLimitEnd(response, time) is { } wait)
        {
            var minutes = Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes));
            return Result<T>.NotSuccessful([$"GitHub is limiting requests. Try again in {minutes} minute(s)."], HttpStatusResult.TooManyRequest);
        }

        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => Result<T>.NotSuccessful(["Your GitHub sign-in is no longer valid. Sign in again."], HttpStatusResult.Unauthorized),
            >= HttpStatusCode.InternalServerError => Result<T>.NotSuccessful(["GitHub has a problem right now. Try again in a few minutes."], HttpStatusResult.ServerError),
            HttpStatusCode.NotFound => Result<T>.NotSuccessful(Messages(body), HttpStatusResult.NotFound),
            HttpStatusCode.Conflict => Result<T>.NotSuccessful(Messages(body), HttpStatusResult.PreconditionFailed),
            _ => Result<T>.NotSuccessful(Messages(body), HttpStatusResult.BadRequest)
        };
    }

    /// <summary>https://docs.github.com/en/rest/using-the-rest-api/best-practices-for-using-the-rest-api</summary>
    private static TimeSpan? RateLimitEnd(HttpResponseMessage response, TimeProvider time)
    {
        if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests))
            return null;

        if (response.Headers.RetryAfter?.Delta is { } delta)
            return delta;

        if (Header("x-ratelimit-remaining") == "0" && long.TryParse(Header("x-ratelimit-reset"), out var reset))
            return DateTimeOffset.FromUnixTimeSeconds(reset) - time.GetUtcNow();

        return response.StatusCode is HttpStatusCode.TooManyRequests ? TimeSpan.FromMinutes(1) : null;

        string Header(string name) => response.Headers.TryGetValues(name, out var values) ? values.First() : null;
    }

    /// <summary>GitHub's own explanation, such as "Name already exists on this account".</summary>
    private static List<string> Messages(string body)
    {
        var messages = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(body);
            Add(document.RootElement);
            if (document.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind is JsonValueKind.Array)
                foreach (var error in errors.EnumerateArray())
                    Add(error);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Not GitHub's usual format. The general message below is used.
        }

        return messages.Count > 0 ? messages : ["GitHub refused the request."];

        void Add(JsonElement element)
        {
            if (element.ValueKind is JsonValueKind.Object && element.TryGetProperty("message", out var inner))
                element = inner;
            if (element.ValueKind is JsonValueKind.String)
                messages.Add(element.GetString());
        }
    }
}

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CustomResume.Library.Tests.GitHub;

/// <summary>Answers like GitHub does for the requests that the app makes, with one repository kept in memory. <see cref="Others"/> adds more.</summary>
internal class FakeGitHub : HttpMessageHandler
{
    public const string Repo = "/repos/me/my-site";
    public const string DataPath = "src/CustomResume.Blazor/wwwroot/database/websiteData.json";

    private readonly Dictionary<string, byte[]> _blobs = [];
    private readonly Dictionary<string, Dictionary<string, string>> _trees = [];
    private readonly Dictionary<string, (string Tree, string Parent, string Message)> _commits = [];

    public FakeGitHub(Dictionary<string, string> files = null)
    {
        Head = Commit(files ?? new() { ["README.md"] = "read me", [DataPath] = "{}", [".github/workflows/deploy.yml"] = "on: push" }, null, "Initial commit");
    }

    public string Head { get; private set; }
    public string ValidToken { get; set; } = "token-1";
    public List<string> Requests { get; } = [];
    public string LastQuery { get; private set; }
    public List<HttpRequestHeadersSnapshot> Headers { get; } = [];

    /// <summary>Answers that are given once, before the usual ones. The key is such as "POST /login/device/code".</summary>
    public Dictionary<string, Queue<Func<HttpResponseMessage>>> Scripted { get; } = [];

    /// <summary>Runs just before the branch is moved, to act as someone else who pushes.</summary>
    public Action BeforeMove { get; set; }

    /// <summary>More repositories, by full name. This account can only read them, unless a test takes them as its own.</summary>
    public Dictionary<string, FakeGitHub> Others { get; } = [];

    public JsonObject Pages { get; set; }
    public Dictionary<string, string> LastForm { get; private set; }
    public JsonNode LastBody { get; private set; }

    public Dictionary<string, string> Files => _trees[_commits[Head].Tree].ToDictionary(file => file.Key, file => Encoding.UTF8.GetString(_blobs[file.Value]));
    public string HeadMessage => _commits[Head].Message;
    public string HeadParent => _commits[Head].Parent;

    public void Script(string request, params Func<HttpResponseMessage>[] answers) => Scripted[request] = new(answers);

    public void Push(string path, string content, string message = "Someone else") => Push(path, Encoding.UTF8.GetBytes(content), message);

    public void Push(string path, byte[] content, string message = "Someone else") =>
        Head = Commit(Tree(new(_trees[_commits[Head].Tree]) { [path] = Blob(content) }), Head, message);

    public void Remove(string path)
    {
        var files = new Dictionary<string, string>(_trees[_commits[Head].Tree]);
        files.Remove(path);
        Head = Commit(Tree(files), Head, "Someone else");
    }

    public static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var key = $"{request.Method} {path}";
        Requests.Add(key);
        LastQuery = request.RequestUri.Query;
        Headers.Add(new(request.Headers.Authorization?.ToString(), request.Headers.TryGetValues("X-GitHub-Api-Version", out var v) ? v.Single() : null));

        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        if (request.RequestUri.Host == "github.com")
            LastForm = body.Split('&').Select(pair => pair.Split('=')).ToDictionary(pair => pair[0], pair => WebUtility.UrlDecode(pair[1]));
        else if (body.Length > 0)
            LastBody = JsonNode.Parse(body);

        if (Scripted.TryGetValue(key, out var answers) && answers.TryDequeue(out var answer))
            return answer();
        if (request.RequestUri.Host == "api.github.com" && request.Headers.Authorization?.Parameter != ValidToken)
            return Json(new { message = "Bad credentials" }, HttpStatusCode.Unauthorized);

        foreach (var (name, other) in Others)
            if (path.StartsWith($"/repos/{name}/", StringComparison.Ordinal))
            {
                other.LastBody = LastBody;
                return other.Answer(request.Method, Repo + path[$"/repos/{name}".Length..], request.RequestUri.Query);
            }

        return Answer(request.Method, path, request.RequestUri.Query);
    }

    private HttpResponseMessage Answer(HttpMethod method, string path, string query)
    {
        var key = $"{method} {path}";
        return key switch
        {
            $"GET {Repo}/git/ref/heads/main" => Json(new { @ref = "refs/heads/main", @object = new { sha = Head, type = "commit" } }),
            _ when key.StartsWith($"GET {Repo}/git/commits/") => Json(new { sha = Last(path), tree = new { sha = _commits[Last(path)].Tree },
                parents = _commits[Last(path)].Parent is { } parent ? new[] { new { sha = parent } } : [] }),
            _ when key.StartsWith($"GET {Repo}/git/trees/") => Json(new
            {
                truncated = false,
                tree = _trees[Last(path)].Select(file => new { path = file.Key, mode = "100644", type = "blob", sha = file.Value })
                    .Append(new { path = "src", mode = "040000", type = "tree", sha = "folder" })
            }),
            // GitHub breaks the lines of base64.
            _ when key.StartsWith($"GET {Repo}/git/blobs/") && _blobs.TryGetValue(Last(path), out var blob) =>
                Json(new { content = Convert.ToBase64String(blob, Base64FormattingOptions.InsertLineBreaks) + "\n", encoding = "base64" }),
            $"GET {Repo}/commits" => Json(History(query)),
            $"POST {Repo}/git/blobs" => Json(new { sha = Blob(Convert.FromBase64String((string)LastBody!["content"])) }, HttpStatusCode.Created),
            $"POST {Repo}/git/trees" => CreateTree(),
            $"POST {Repo}/git/commits" => Json(new { sha = Commit((string)LastBody!["tree"], (string)LastBody["parents"]![0], (string)LastBody["message"]) }, HttpStatusCode.Created),
            $"PATCH {Repo}/git/refs/heads/main" => Move(),
            $"GET {Repo}/pages" when Pages is not null => Json(Pages),
            $"POST {Repo}/pages" => SetPages(HttpStatusCode.Created),
            $"PUT {Repo}/pages" => SetPages(HttpStatusCode.NoContent),
            _ => Json(new { message = "Not Found" }, HttpStatusCode.NotFound)
        };
    }

    private HttpResponseMessage CreateTree()
    {
        var files = new Dictionary<string, string>(_trees[(string)LastBody!["base_tree"]]);
        foreach (var entry in LastBody["tree"]!.AsArray())
        {
            var path = (string)entry!["path"];
            if (entry["content"] is { } content)
            {
                files[path] = Blob(Encoding.UTF8.GetBytes((string)content));
                continue;
            }

            // GitHub needs the null to be written out. Without it the entry is refused.
            if (entry.AsObject().ContainsKey("sha") is false)
                return Json(new { message = "Must supply tree.sha or tree.content" }, HttpStatusCode.UnprocessableEntity);
            if (entry["sha"] is { } sha)
                files[path] = (string)sha;
            else if (files.Remove(path) is false)
                return Json(new { message = "GitRPC::BadObjectState" }, HttpStatusCode.UnprocessableEntity);
        }

        return Json(new { sha = Tree(files) }, HttpStatusCode.Created);
    }

    private HttpResponseMessage Move()
    {
        BeforeMove?.Invoke();
        var commit = (string)LastBody!["sha"];
        if ((bool)LastBody["force"] is false && _commits[commit].Parent != Head)
            return Json(new { message = "Update is not a fast forward" }, HttpStatusCode.UnprocessableEntity);

        Head = commit;
        return Json(new { @object = new { sha = commit } });
    }

    private HttpResponseMessage SetPages(HttpStatusCode status)
    {
        Pages = LastBody!.DeepClone().AsObject();
        Pages["html_url"] = "https://me.github.io/my-site/";
        return status is HttpStatusCode.NoContent ? new(status) : Json(Pages, status);
    }

    /// <summary>The commits from the one in "sha" to the first, in pages.</summary>
    private IEnumerable<object> History(string query)
    {
        var values = query.TrimStart('?').Split('&').Select(pair => pair.Split('=')).ToDictionary(pair => pair[0], pair => pair[1]);
        var commits = new List<object>();
        for (var sha = values["sha"]; sha is not null; sha = _commits[sha].Parent)
            commits.Add(new { sha, commit = new { message = _commits[sha].Message } });
        var size = int.Parse(values["per_page"]);
        return commits.Skip((int.Parse(values["page"]) - 1) * size).Take(size);
    }

    private string Blob(byte[] bytes)
    {
        var sha = Convert.ToHexStringLower(SHA1.HashData([.. Encoding.ASCII.GetBytes($"blob {bytes.Length}\0"), .. bytes]));
        _blobs[sha] = bytes;
        return sha;
    }

    private string Tree(Dictionary<string, string> files)
    {
        var sha = $"tree-{_trees.Count}";
        _trees[sha] = files;
        return sha;
    }

    private string Commit(Dictionary<string, string> files, string parent, string message) =>
        Commit(Tree(files.ToDictionary(file => file.Key, file => Blob(Encoding.UTF8.GetBytes(file.Value)))), parent, message);

    private string Commit(string tree, string parent, string message)
    {
        var sha = _commits.Count.ToString("x40");
        _commits[sha] = (tree, parent, message);
        return sha;
    }

    private static string Last(string path) => path[(path.LastIndexOf('/') + 1)..];

    internal record HttpRequestHeadersSnapshot(string Authorization, string ApiVersion);
}

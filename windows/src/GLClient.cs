using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MudiTray;

public enum GLErrorKind { Unreachable, BadLogin, BadResponse }

public sealed class GLException(GLErrorKind kind, string? detail = null) : Exception(kind switch
{
    GLErrorKind.Unreachable => $"Can't reach the Mudi: {detail}",
    GLErrorKind.BadLogin => "Login failed. Check the admin password.",
    _ => "Unexpected response from the router.",
})
{
    public GLErrorKind Kind => kind;
}

/// <summary>Signs in to GL.iNet firmware 4.x over JSON-RPC (POST /rpc).</summary>
public sealed class GLClient
{
    // The router is on the LAN: never go through a system proxy.
    static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    readonly string username, password;
    readonly Uri url;

    public GLClient(string host, string username, string password)
    {
        this.username = username;
        this.password = password;
        url = new Uri(BaseUrl(host) + "/rpc");
    }

    public static string BaseUrl(string host) =>
        (host.StartsWith("http://") || host.StartsWith("https://") ? host : "http://" + host).TrimEnd('/');

    public static bool IsValidHost(string host) =>
        host.Length > 0 && Uri.TryCreate(BaseUrl(host) + "/rpc", UriKind.Absolute, out var u) && u.Host.Length > 0;

    async Task<JsonNode?> Raw(string method, JsonNode parameters)
    {
        var body = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = Random.Shared.Next(1, 1_000_000),
            ["method"] = method,
            ["params"] = parameters,
        };
        string text;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var resp = await Http.PostAsync(url, content, cts.Token);
            text = await resp.Content.ReadAsStringAsync(cts.Token);
        }
        catch (OperationCanceledException) { throw new GLException(GLErrorKind.Unreachable, "timed out"); }
        catch (HttpRequestException e) { throw new GLException(GLErrorKind.Unreachable, e.Message); }
        catch (System.IO.IOException e) { throw new GLException(GLErrorKind.Unreachable, e.Message); }

        JsonObject? obj;
        try { obj = JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { obj = null; }
        if (obj is null) throw new GLException(GLErrorKind.BadResponse);

        // The router reports a wrong password as an error, sometimes inside a successful answer.
        if (obj["error"] is JsonObject || J.Int(J.Path(obj["result"], "err_code")) is not (null or 0))
            throw new GLException(GLErrorKind.BadLogin);
        return obj["result"];
    }

    /// <summary>Returns the id of a new session.</summary>
    public async Task<string> Login()
    {
        if (password.Length == 0) throw new GLException(GLErrorKind.BadLogin);
        var c = await Raw("challenge", new JsonObject { ["username"] = username });
        if (J.Str(J.Path(c, "salt")) is not { } salt || J.Str(J.Path(c, "nonce")) is not { } nonce)
            throw new GLException(GLErrorKind.BadResponse);
        var cipher = UnixCrypt.Crypt(password, salt, J.Int(J.Path(c, "alg")) ?? 1)
            ?? throw new GLException(GLErrorKind.BadResponse);
        var hash = UnixCrypt.HexHash($"{username}:{cipher}:{nonce}", J.Str(J.Path(c, "hash-method")) ?? "md5");
        var res = await Raw("login", new JsonObject { ["username"] = username, ["hash"] = hash });
        return J.Str(J.Path(res, "sid")) ?? throw new GLException(GLErrorKind.BadLogin);
    }
}

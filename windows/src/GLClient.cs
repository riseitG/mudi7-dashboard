using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MudiTray;

public enum GLErrorKind { Unreachable, BadLogin, AccessDenied, Rpc, BadResponse }

public sealed class GLException(GLErrorKind kind, string? detail = null, int code = 0) : Exception(kind switch
{
    GLErrorKind.Unreachable => $"Can't reach the Mudi: {detail}",
    GLErrorKind.BadLogin => "Login failed. Check the admin password.",
    GLErrorKind.AccessDenied => "Session expired.",
    GLErrorKind.Rpc => $"Router error {code}: {detail}",
    _ => "Unexpected response from the router.",
})
{
    public GLErrorKind Kind => kind;

    public bool IsMethodMissing => kind == GLErrorKind.Rpc &&
        (code == -32601 || Has("method not found"));

    bool Has(string s) => detail?.Contains(s, StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>Minimal client for GL.iNet firmware 4.x JSON-RPC (POST /rpc).</summary>
public sealed class GLClient
{
    // The router is on the LAN: never go through a system proxy.
    static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    readonly SemaphoreSlim slots = new(6);
    readonly SemaphoreSlim loginLock = new(1);
    readonly SemaphoreSlim modemLane = new(1);
    readonly string username, password;
    readonly Uri url;
    string? sid;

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

    async Task<JsonNode?> Raw(string method, JsonNode parameters, double timeout)
    {
        var body = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = Random.Shared.Next(1, 1_000_000),
            ["method"] = method,
            ["params"] = parameters,
        };
        string text;
        await slots.WaitAsync();   // the timeout starts once a slot is free
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var resp = await Http.PostAsync(url, content, cts.Token);
            text = await resp.Content.ReadAsStringAsync(cts.Token);
        }
        catch (OperationCanceledException) { throw new GLException(GLErrorKind.Unreachable, "timed out"); }
        catch (HttpRequestException e) { throw new GLException(GLErrorKind.Unreachable, e.Message); }
        catch (System.IO.IOException e) { throw new GLException(GLErrorKind.Unreachable, e.Message); }
        finally { slots.Release(); }

        JsonObject? obj;
        try { obj = JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { obj = null; }
        if (obj is null) throw new GLException(GLErrorKind.BadResponse);

        if (obj["error"] is JsonObject err)
        {
            var code = J.Int(err["code"]) ?? 0;
            var msg = J.Str(err["message"]) ?? "unknown";
            if (code == -32000 || msg.Contains("access denied", StringComparison.OrdinalIgnoreCase))
                throw new GLException(GLErrorKind.AccessDenied);
            throw new GLException(GLErrorKind.Rpc, msg, code);
        }
        // Some modules report a failure inside a successful answer.
        if (obj["result"] is JsonObject r && J.Int(r["err_code"]) is { } failed and not 0)
            throw new GLException(GLErrorKind.Rpc, J.Str(r["err_msg"]) ?? "unknown", failed);
        return obj["result"];
    }

    async Task Login()
    {
        if (password.Length == 0) throw new GLException(GLErrorKind.BadLogin);
        try
        {
            var c = await Raw("challenge", new JsonObject { ["username"] = username }, 6);
            if (J.Str(J.Path(c, "salt")) is not { } salt || J.Str(J.Path(c, "nonce")) is not { } nonce)
                throw new GLException(GLErrorKind.BadResponse);
            var cipher = UnixCrypt.Crypt(password, salt, J.Int(J.Path(c, "alg")) ?? 1)
                ?? throw new GLException(GLErrorKind.BadResponse);
            var hash = UnixCrypt.HexHash($"{username}:{cipher}:{nonce}", J.Str(J.Path(c, "hash-method")) ?? "md5");
            var res = await Raw("login", new JsonObject { ["username"] = username, ["hash"] = hash }, 6);
            sid = J.Str(J.Path(res, "sid")) ?? throw new GLException(GLErrorKind.BadLogin);
        }
        catch (GLException e) when (e.Kind is GLErrorKind.AccessDenied or GLErrorKind.Rpc)
        {
            throw new GLException(GLErrorKind.BadLogin);
        }
    }

    /// <summary>Logs in unless another caller already replaced the stale session.</summary>
    async Task<string> Session(string? stale)
    {
        await loginLock.WaitAsync();
        try
        {
            if (sid is null || sid == stale) { sid = null; await Login(); }
            return sid!;
        }
        finally { loginLock.Release(); }
    }

    /// <summary>Logs in and returns the session id, for use outside this client.</summary>
    public Task<string> NewSession() => Session(sid);

    /// <summary>Authenticated call; logs in (again) on demand.</summary>
    public async Task<JsonNode?> Call(string module, string function, JsonObject? args = null, double timeout = 6)
    {
        if (module != "modem") return await CallNow(module, function, args, timeout);
        // The modem handles one request at a time; overlapping ones can come back empty.
        await modemLane.WaitAsync();
        try { return await CallNow(module, function, args, Math.Max(timeout, 10)); }
        finally { modemLane.Release(); }
    }

    async Task<JsonNode?> CallNow(string module, string function, JsonObject? args, double timeout)
    {
        Task<JsonNode?> Send(string session) =>
            Raw("call", new JsonArray(session, module, function, args?.DeepClone() ?? new JsonObject()), timeout);

        var s = sid ?? await Session(null);
        try { return await Send(s); }
        catch (GLException e) when (e.Kind == GLErrorKind.AccessDenied) { return await Send(await Session(s)); }
    }

    /// <summary>Reachability check that needs no login.</summary>
    public async Task<bool> Ping()
    {
        try { await Raw("challenge", new JsonObject { ["username"] = username }, 6); return true; }
        catch (GLException e) { return e.Kind is GLErrorKind.Rpc or GLErrorKind.AccessDenied; }
    }
}

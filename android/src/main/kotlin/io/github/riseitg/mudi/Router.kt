package io.github.riseitg.mudi

import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import org.json.JSONException
import org.json.JSONObject

class LoginException(message: String, val rejected: Boolean = false) : Exception(message)

/** Signs in to GL.iNet firmware 4.x over JSON-RPC (POST /rpc). */
object Router {
    fun baseUrl(host: String): String =
        (if (host.startsWith("http://") || host.startsWith("https://")) host else "http://$host").trimEnd('/')

    fun isValidHost(host: String): Boolean =
        try { !URI(baseUrl(host)).host.isNullOrEmpty() } catch (_: Exception) { false }

    /** Returns the id of a new session. Throws IOException if the router can't be reached. */
    fun login(host: String, user: String, password: String): String {
        val c = call(host, "challenge", JSONObject().put("username", user))
        val salt = c.optString("salt")
        val nonce = c.optString("nonce")
        if (salt.isEmpty() || nonce.isEmpty()) throw badResponse()
        val cipher = UnixCrypt.crypt(password, salt, c.optInt("alg", 1)) ?: throw badResponse()
        val hash = UnixCrypt.hexHash("$user:$cipher:$nonce", c.optString("hash-method", "md5"))
        return call(host, "login", JSONObject().put("username", user).put("hash", hash)).optString("sid").ifEmpty { throw rejected() }
    }

    private fun badResponse() = LoginException("Unexpected response from the router.")
    private fun rejected() = LoginException("Login failed. Check the admin password.", rejected = true)

    private fun call(host: String, method: String, params: JSONObject): JSONObject {
        val body = JSONObject().put("jsonrpc", "2.0").put("id", 1).put("method", method).put("params", params)
        val http = URL(baseUrl(host) + "/rpc").openConnection() as HttpURLConnection
        val answer = try {
            http.connectTimeout = 5000
            http.readTimeout = 5000
            http.instanceFollowRedirects = false
            http.doOutput = true
            http.setRequestProperty("Content-Type", "application/json")
            http.outputStream.use { it.write(body.toString().toByteArray()) }
            if (http.responseCode != 200) throw badResponse()
            http.inputStream.use { it.readBytes() }.decodeToString()
        } finally {
            http.disconnect()
        }
        val json = try { JSONObject(answer) } catch (_: JSONException) { throw badResponse() }
        // The router reports a wrong password as an error, sometimes inside a successful answer.
        val result = json.optJSONObject("result")
        if (json.optJSONObject("error") != null || (result != null && result.optInt("err_code") != 0)) throw rejected()
        return result ?: throw badResponse()
    }
}

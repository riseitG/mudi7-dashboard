package io.github.riseitg.mudi

import android.annotation.SuppressLint
import android.app.Activity
import android.content.ActivityNotFoundException
import android.content.Intent
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.Uri
import android.os.Bundle
import android.os.SystemClock
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.inputmethod.InputMethodManager
import android.webkit.CookieManager
import android.webkit.RenderProcessGoneDetail
import android.webkit.ValueCallback
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.Button
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import java.io.IOException
import java.security.GeneralSecurityException
import kotlin.concurrent.thread

/** Shows the router's admin page, signed in. The login form only appears when signing in fails. */
class MainActivity : Activity() {
    private val settings by lazy { Settings(this) }
    private lateinit var root: FrameLayout
    private var web: WebView? = null
    private var home = Uri.EMPTY
    private var lastSignIn = 0L
    private var rejected = false
    private var started = false
    private var upload: ValueCallback<Array<Uri>>? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // Keeps the content clear of the status bar, navigation bar and keyboard.
        root = FrameLayout(this).apply { fitsSystemWindows = true }
        setContentView(root)
        if (settings.password.isEmpty()) showLogin(null) else connect()
    }

    override fun onDestroy() {
        closePage()
        super.onDestroy()
    }

    // ---- Signing in ----

    private fun connect() {
        show(TextView(this).apply {
            text = "Connecting to the Mudi…"
            gravity = Gravity.CENTER
        })
        home = Uri.parse(Router.baseUrl(settings.host) + "/")
        signIn(::openPage) { showLogin(it.message) }
    }

    private fun signIn(done: (String) -> Unit, failed: (LoginException) -> Unit) {
        lastSignIn = SystemClock.elapsedRealtime()
        val (host, user, password) = Triple(settings.host, settings.user, settings.password)
        thread {
            val result = runCatching { loginOnAnyNetwork(host, user, password) }
            runOnUiThread {
                if (isDestroyed) return@runOnUiThread
                result.fold(done) { failed(it as? LoginException ?: LoginException("Failed: ${it.message}")) }
            }
        }
    }

    /**
     * While the Mudi has no internet, Android sends everything over mobile data, where the router can't be reached.
     * In that case the whole app, web page included, moves to the Wi-Fi network.
     */
    private fun loginOnAnyNetwork(host: String, user: String, password: String): String {
        val cm = getSystemService(ConnectivityManager::class.java)
        @Suppress("DEPRECATION")
        val wifi = cm.allNetworks.filter {
            val caps = cm.getNetworkCapabilities(it)
            caps != null && caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) && !caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
        }
        var error: IOException? = null
        for (network in (listOf(cm.boundNetworkForProcess, null) + wifi).distinct()) {
            cm.bindProcessToNetwork(network)
            try { return Router.login(host, user, password) } catch (e: IOException) { error = e }
        }
        cm.bindProcessToNetwork(null)
        throw LoginException("Can't reach the Mudi. Is the phone in its Wi-Fi?\n(${error?.message})")
    }

    // ---- The admin page ----

    @SuppressLint("SetJavaScriptEnabled")
    private fun openPage(session: String) {
        rejected = false
        started = false
        val view = web ?: WebView(this).also {
            web = it
            it.settings.javaScriptEnabled = true
            it.settings.domStorageEnabled = true
            it.settings.useWideViewPort = true
            it.webViewClient = Page()
            it.webChromeClient = Uploads()
            show(it)
        }
        // The page keeps its session in a cookie. Without one it shows its own login form.
        CookieManager.getInstance().setCookie(home.toString(), "Admin-Token=$session; path=/") { view.loadUrl(home.toString()) }
    }

    private fun closePage() {
        val view = web ?: return
        web = null
        root.removeView(view)
        view.destroy()
    }

    private inner class Page : WebViewClient() {
        override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
            val to = request.url
            if (to.host == home.host) return false
            // Links to other sites belong in the browser.
            if (to.scheme == "http" || to.scheme == "https") {
                try { startActivity(Intent(Intent.ACTION_VIEW, to)) } catch (_: ActivityNotFoundException) { }
            }
            return true
        }

        override fun doUpdateVisitedHistory(view: WebView, url: String, isReload: Boolean) {
            val route = Uri.parse(url).fragment ?: return
            if (route.startsWith("/login")) signInAgain()
            else if (!started && route.length > 1) {
                // Otherwise "back" on the first page would lead to the redirect or the expired session before it.
                started = true
                view.post { view.clearHistory() }
            }
        }

        override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
            if (request.isForMainFrame) view.post { fail("Can't reach the Mudi: ${error.description}") }
        }

        override fun onRenderProcessGone(view: WebView, detail: RenderProcessGoneDetail): Boolean {
            closePage()
            connect()
            return true
        }
    }

    /** For example when the session has expired while the phone was asleep. */
    private fun signInAgain() {
        // Don't loop if the router rejects the new session, or hammer it with a wrong password: it locks logins.
        if (rejected || SystemClock.elapsedRealtime() - lastSignIn < 30_000) return
        signIn({ if (web != null) openPage(it) }) { rejected = it.rejected }
    }

    private fun fail(message: String) {
        if (web == null) return
        closePage()
        showLogin(message)
    }

    /** Lets the page pick files, for example a firmware or a VPN configuration. */
    private inner class Uploads : WebChromeClient() {
        override fun onShowFileChooser(view: WebView, callback: ValueCallback<Array<Uri>>, params: FileChooserParams): Boolean {
            upload?.onReceiveValue(null)
            upload = callback
            // Any type: Android doesn't know the extensions the page asks for.
            val pick = Intent(Intent.ACTION_GET_CONTENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*")
            try {
                startActivityForResult(pick, 1)
            } catch (_: ActivityNotFoundException) {
                upload = null
                return false
            }
            return true
        }
    }

    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        upload?.onReceiveValue(WebChromeClient.FileChooserParams.parseResult(resultCode, data))
        upload = null
    }

    @Suppress("DEPRECATION")
    @Deprecated("Replaced by OnBackInvokedCallback, which needs Android 13")
    override fun onBackPressed() {
        val view = web
        if (view != null && view.canGoBack()) view.goBack() else super.onBackPressed()
    }

    // ---- Login form ----

    private fun show(view: View) {
        root.removeAllViews()
        root.addView(view, MATCH_PARENT, MATCH_PARENT)
    }

    private fun showLogin(message: String?) {
        val space = (16 * resources.displayMetrics.density).toInt()
        val text = InputType.TYPE_CLASS_TEXT
        val form = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(space, space * 2, space, space)
        }
        fun add(view: View) = form.addView(view, MATCH_PARENT, WRAP_CONTENT)
        fun label(label: String, size: Float = 14f) = TextView(this).apply { this.text = label; textSize = size }
        fun input(name: String, value: String, type: Int): EditText {
            val field = View.generateViewId()
            add(label(name).apply { setPadding(0, space, 0, 0); labelFor = field })
            return EditText(this).apply {
                inputType = type
                setText(value)
                id = field
                add(this)
            }
        }

        add(label("Connect to the Mudi", 22f))
        val host = input("Address", settings.host, text or InputType.TYPE_TEXT_VARIATION_URI)
        val user = input("Username", settings.user, text or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS)
        val password = input("Password", "", text or InputType.TYPE_TEXT_VARIATION_PASSWORD)
        val saved = settings.password.isNotEmpty()
        add(label(if (saved) "Leave the password empty to keep the saved one." else "Use the password of the Mudi's admin page."))
        val error = label(message ?: "").apply {
            setTextColor(0xFFFF7B78.toInt())
            setPadding(0, space, 0, 0)
        }

        fun save() {
            val address = host.text.toString().trim()
            when {
                !Router.isValidHost(address) -> error.text = "That address isn't valid."
                password.text.isEmpty() && !saved -> error.text = "Enter the Mudi's admin password."
                else -> try {
                    settings.save(address, user.text.toString().trim(), password.text.toString())
                    currentFocus?.let {
                        getSystemService(InputMethodManager::class.java).hideSoftInputFromWindow(it.windowToken, 0)
                    }
                    connect()
                } catch (e: GeneralSecurityException) {
                    error.text = "Couldn't save the password: ${e.message}"
                }
            }
        }
        password.setOnEditorActionListener { _, _, _ -> save(); true }
        add(Button(this).apply {
            this.text = "Connect"
            setOnClickListener { save() }
        })
        add(error)
        show(ScrollView(this).apply { addView(form) })
    }
}

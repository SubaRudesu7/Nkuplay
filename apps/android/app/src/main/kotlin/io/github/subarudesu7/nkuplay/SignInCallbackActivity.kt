package io.github.subarudesu7.nkuplay

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import uniffi.nkuplay_protocol.Command

/**
 * Bangumi 授权完，浏览器转到 `nkuplay://callback?code=…&state=…`，系统按清单把它交到这里：
 * 把地址交给引擎去换令牌，回到应用原来的那一页，自己马上关掉（没有界面）。
 */
class SignInCallbackActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        intent?.dataString?.let { url ->
            (application as NkuplayApp).engine.send(Command.FinishSignIn(url))
        }
        // 授权页如果开在应用自己的任务里，CLEAR_TOP 把它一起关掉。
        startActivity(
            Intent(this, MainActivity::class.java)
                .addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP),
        )
        finish()
    }
}

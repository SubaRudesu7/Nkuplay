package io.github.subarudesu7.nkuplay.ui

import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/**
 * 浮在底部的东西（页面胶囊）离屏幕底边 [distance]（效果图是 30，手势条在它下面），
 * 但至少在导航栏上面 6：三键导航的手机上不压住按钮。
 */
@Composable
fun Modifier.floatingBottom(distance: Dp = 30.dp): Modifier {
    val navigation = WindowInsets.navigationBars.asPaddingValues().calculateBottomPadding()
    return padding(bottom = maxOf(distance, navigation + 6.dp))
}

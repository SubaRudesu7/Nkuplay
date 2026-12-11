package io.github.subarudesu7.nkuplay.ui

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.paint
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.addPathNodes
import androidx.compose.ui.graphics.vector.rememberVectorPainter
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/**
 * 图标：Fluent UI System Icons（MIT，github.com/microsoft/fluentui-system-icons），和 Windows 版的
 * Segoe Fluent Icons 一个样子。只收用到的，20 像素、Regular 那一套的路径原样抄过来。
 */
object NkIcons {
    val ChevronDown = fluent(
        "ChevronDown",
        "M15.8537 7.64582C16.0493 7.84073 16.0499 8.15731 15.855 8.35292L10.39 13.8374C10.1751 14.0531 " +
            "9.82574 14.0531 9.6108 13.8374L4.14582 8.35292C3.9509 8.15731 3.95147 7.84073 4.14708 7.64582C4.34269 " +
            "7.4509 4.65927 7.45147 4.85418 7.64708L10.0004 12.8117L15.1466 7.64708C15.3415 7.45147 15.6581 7.4509 " +
            "15.8537 7.64582Z",
    )
    val ChevronLeft = fluent(
        "ChevronLeft",
        "M12.3534 15.8537C12.1585 16.0493 11.8419 16.0499 11.6463 15.855L6.16178 10.39C5.94607 10.1751 5.94607 " +
            "9.82574 6.16178 9.6108L11.6463 4.14582C11.8419 3.9509 12.1585 3.95147 12.3534 4.14708C12.5483 4.34269 " +
            "12.5477 4.65927 12.3521 4.85418L7.18753 10.0004L12.3521 15.1466C12.5477 15.3415 12.5483 15.6581 " +
            "12.3534 15.8537Z",
    )
    val Checkmark = fluent(
        "Checkmark",
        "M3.37371 10.1678C3.19025 9.96143 2.87421 9.94284 2.66782 10.1263C2.46143 10.3098 2.44284 10.6258 2.6263 " +
            "10.8322L6.6263 15.3322C6.81743 15.5472 7.15013 15.557 7.35356 15.3536L17.8536 4.85355C18.0488 4.65829 " +
            "18.0488 4.34171 17.8536 4.14645C17.6583 3.95118 17.3417 3.95118 17.1465 4.14645L7.02141 14.2715L3.37371 " +
            "10.1678Z",
    )
    val Dismiss = fluent(
        "Dismiss",
        "M4.08859 4.21569L4.14645 4.14645C4.32001 3.97288 4.58944 3.9536 4.78431 4.08859L4.85355 4.14645L10 " +
            "9.293L15.1464 4.14645C15.32 3.97288 15.5894 3.9536 15.7843 4.08859L15.8536 4.14645C16.0271 4.32001 " +
            "16.0464 4.58944 15.9114 4.78431L15.8536 4.85355L10.707 10L15.8536 15.1464C16.0271 15.32 16.0464 15.5894 " +
            "15.9114 15.7843L15.8536 15.8536C15.68 16.0271 15.4106 16.0464 15.2157 15.9114L15.1464 15.8536L10 " +
            "10.707L4.85355 15.8536C4.67999 16.0271 4.41056 16.0464 4.21569 15.9114L4.14645 15.8536C3.97288 15.68 " +
            "3.9536 15.4106 4.08859 15.2157L4.14645 15.1464L9.293 10L4.14645 4.85355C3.97288 4.67999 3.9536 4.41056 " +
            "4.08859 4.21569L4.14645 4.14645L4.08859 4.21569Z",
    )
}

private fun fluent(name: String, path: String): ImageVector =
    ImageVector.Builder(name, 20.dp, 20.dp, 20f, 20f)
        .addPath(addPathNodes(path), fill = SolidColor(Color.Black))
        .build()

/** 画一个图标，染成 [color]。 */
@Composable
fun Icon(icon: ImageVector, size: Dp, color: Color, modifier: Modifier = Modifier) {
    Box(
        modifier
            .size(size)
            .paint(rememberVectorPainter(icon), colorFilter = ColorFilter.tint(color)),
    )
}

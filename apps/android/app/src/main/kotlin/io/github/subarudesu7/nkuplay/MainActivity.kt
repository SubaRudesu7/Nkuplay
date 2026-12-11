package io.github.subarudesu7.nkuplay

import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.os.Environment
import android.provider.Settings
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.player.PlayerActivity
import io.github.subarudesu7.nkuplay.ui.DesignActivity
import java.io.File

/**
 * 第 1 步的临时首页：列出 Movies 和 Download 里的视频，点一个就播。
 * 真正的首页、媒体库以后照效果图做。
 */
class MainActivity : ComponentActivity() {
    private var videos by mutableStateOf<List<File>>(emptyList())
    private var allowed by mutableStateOf(false)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent {
            Videos(
                allowed = allowed,
                videos = videos,
                onAllow = ::askForFiles,
                onPlay = { PlayerActivity.open(this, it.path) },
                onDesign = { DesignActivity.open(this) },
            )
        }
    }

    override fun onResume() {
        super.onResume()
        // 从系统设置开了权限回来，重新看一遍。
        allowed = Environment.isExternalStorageManager()
        videos = if (allowed) findVideos() else emptyList()
    }

    private fun askForFiles() {
        startActivity(
            Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION, Uri.parse("package:$packageName")),
        )
    }

    private fun findVideos(): List<File> {
        val roots = listOf(Environment.DIRECTORY_MOVIES, Environment.DIRECTORY_DOWNLOADS)
            .map { Environment.getExternalStoragePublicDirectory(it) }
        return roots.flatMap { root ->
            root.walkTopDown().maxDepth(3).filter { it.isFile && it.extension.lowercase() in VIDEO_TYPES }.toList()
        }.sortedBy { it.name }
    }

    private companion object {
        val VIDEO_TYPES = setOf("mkv", "mp4", "m4v", "avi", "mov", "webm", "ts", "flv")
    }
}

@Composable
private fun Videos(
    allowed: Boolean,
    videos: List<File>,
    onAllow: () -> Unit,
    onPlay: (File) -> Unit,
    onDesign: () -> Unit,
) {
    val text = TextStyle(color = Color(0xFF1B1B1B), fontSize = 15.sp)
    Column(
        Modifier
            .fillMaxSize()
            .background(Color(0xFFFBFBFD))
            .safeDrawingPadding()
            .padding(16.dp),
    ) {
        BasicText(
            "零件",
            style = text.copy(color = Color(0xFF005FB8)),
            modifier = Modifier.clickable(onClick = onDesign).padding(vertical = 12.dp),
        )
        if (!allowed) {
            BasicText(
                "允许访问所有文件",
                style = text.copy(color = Color(0xFF005FB8)),
                modifier = Modifier.clickable(onClick = onAllow).padding(vertical = 12.dp),
            )
        } else {
            LazyColumn {
                items(videos) { video ->
                    BasicText(
                        video.name,
                        style = text,
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable { onPlay(video) }
                            .padding(vertical = 12.dp),
                    )
                }
            }
        }
    }
}

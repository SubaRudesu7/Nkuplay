package io.github.subarudesu7.nkuplay.player

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ServiceInfo
import android.graphics.drawable.Icon
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.media.MediaMetadata
import android.media.session.MediaSession
import android.media.session.PlaybackState
import android.os.IBinder
import android.os.SystemClock
import io.github.subarudesu7.nkuplay.EngineHost
import io.github.subarudesu7.nkuplay.NkuplayApp
import io.github.subarudesu7.nkuplay.R
import kotlinx.coroutines.MainScope
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.PlayPhase
import uniffi.nkuplay_protocol.Playback
import uniffi.nkuplay_protocol.State

/**
 * 放视频期间的前台服务：切到后台、锁屏时接着放声音。管这几件事：
 * - MediaSession：锁屏和通知栏的播放控制、耳机和蓝牙的按键；
 * - 媒体通知（前台服务要有通知）；
 * - 音频焦点：别的应用要放声音、来电时暂停，临时让出的回来接着放；拔耳机暂停。
 * 播放页打开时启动，引擎关掉视频就自己停。
 */
class PlaybackService : Service() {
    private val engine: EngineHost get() = (application as NkuplayApp).engine
    private val scope = MainScope()
    private val audio by lazy { getSystemService(AudioManager::class.java) }
    private lateinit var session: MediaSession

    /** 现在的总时长（毫秒），跳转用。 */
    private var duration = 0L
    private var playing = false
    private var holdsFocus = false
    /** 临时让出焦点时是我们暂停的：拿回焦点就接着放。 */
    private var resumeOnGain = false
    private var noisyRegistered = false
    /** 见过打开着的视频：之后视频关了服务才停（刚启动时引擎可能还没打开）。 */
    private var seen = false

    private val focus by lazy {
        AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
            .setAudioAttributes(
                AudioAttributes.Builder()
                    .setUsage(AudioAttributes.USAGE_MEDIA)
                    .setContentType(AudioAttributes.CONTENT_TYPE_MOVIE)
                    .build(),
            )
            .setOnAudioFocusChangeListener(::onFocusChange)
            .build()
    }

    /** 拔耳机、断开蓝牙耳机：声音要从外放出来之前先暂停。 */
    private val noisy = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            if (intent.action == AudioManager.ACTION_AUDIO_BECOMING_NOISY) engine.send(Command.Pause)
        }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        session = MediaSession(this, "Nkuplay").apply {
            setCallback(
                object : MediaSession.Callback() {
                    override fun onPlay() = engine.send(Command.Play)

                    override fun onPause() = engine.send(Command.Pause)

                    override fun onStop() = engine.send(Command.Pause)

                    override fun onSkipToNext() = engine.send(Command.PlayNext)

                    override fun onSkipToPrevious() = engine.send(Command.PlayPrevious)

                    override fun onSeekTo(position: Long) {
                        if (duration > 0) engine.send(Command.Seek(position.toDouble() / duration))
                    }
                },
            )
            setSessionActivity(openPlayer())
            isActive = true
        }
        getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(CHANNEL, "播放", NotificationManager.IMPORTANCE_LOW).apply { setShowBadge(false) },
        )
        startForeground(NOTIFICATION, notification(engine.state.value), ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK)
        scope.launch {
            engine.state.combine(engine.playback) { state, playback -> state to playback }.collect { (state, playback) ->
                update(state, playback)
            }
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        // 通知上的按钮（Android 12 的通知不从 MediaSession 取按钮，自己放）。
        when (intent?.action) {
            ACTION_TOGGLE -> engine.send(Command.TogglePlay)
            ACTION_NEXT -> engine.send(Command.PlayNext)
            ACTION_PREVIOUS -> engine.send(Command.PlayPrevious)
        }
        return START_NOT_STICKY
    }

    override fun onDestroy() {
        scope.cancel()
        // 播放页直接停服务时不一定走过 update 里的收尾：通知在这里撤掉，不留在通知栏。
        stopForeground(STOP_FOREGROUND_REMOVE)
        getSystemService(NotificationManager::class.java).cancel(NOTIFICATION)
        dropFocus()
        session.isActive = false
        session.release()
        super.onDestroy()
    }

    /** 引擎的状态变了：更新锁屏和通知上的标题、进度、按钮，按要不要出声拿或放音频焦点。 */
    private fun update(state: State?, playback: Playback?) {
        if (state == null || !state.hasVideo) {
            // 视频关了：服务也停。
            if (seen) {
                stopForeground(STOP_FOREGROUND_REMOVE)
                stopSelf()
            }
            return
        }
        seen = true
        duration = playback?.durationMs ?: 0L
        val wasPlaying = playing
        playing = playback?.phase == PlayPhase.PLAYING || playback?.phase == PlayPhase.BUFFERING
        session.setMetadata(
            MediaMetadata.Builder()
                .putString(MediaMetadata.METADATA_KEY_TITLE, state.playTitle)
                .putString(MediaMetadata.METADATA_KEY_ARTIST, state.playSubtitle)
                .putLong(MediaMetadata.METADATA_KEY_DURATION, duration)
                .build(),
        )
        var actions = PlaybackState.ACTION_PLAY_PAUSE or PlaybackState.ACTION_PLAY or PlaybackState.ACTION_PAUSE or
            PlaybackState.ACTION_SEEK_TO
        if (state.hasNext) actions = actions or PlaybackState.ACTION_SKIP_TO_NEXT
        if (state.hasPrevious) actions = actions or PlaybackState.ACTION_SKIP_TO_PREVIOUS
        session.setPlaybackState(
            PlaybackState.Builder()
                .setActions(actions)
                .setState(
                    if (playing) PlaybackState.STATE_PLAYING else PlaybackState.STATE_PAUSED,
                    playback?.positionMs ?: 0L,
                    if (playing) (if (state.fast) state.holdSpeed / 10f else state.speed.toFloat()) else 0f,
                    SystemClock.elapsedRealtime(),
                )
                .build(),
        )
        getSystemService(NotificationManager::class.java).notify(NOTIFICATION, notification(state))
        if (playing && !wasPlaying) startedPlaying()
    }

    /** 开始出声：拿音频焦点（拿不到就暂停），听拔耳机。 */
    private fun startedPlaying() {
        if (!holdsFocus) {
            holdsFocus = audio.requestAudioFocus(focus) == AudioManager.AUDIOFOCUS_REQUEST_GRANTED
            if (!holdsFocus) {
                engine.send(Command.Pause)
                return
            }
        }
        if (!noisyRegistered) {
            registerReceiver(noisy, IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY), RECEIVER_NOT_EXPORTED)
            noisyRegistered = true
        }
    }

    private fun onFocusChange(change: Int) {
        when (change) {
            AudioManager.AUDIOFOCUS_LOSS -> {
                // 别的应用要一直放：暂停，不自己接着放。
                holdsFocus = false
                resumeOnGain = false
                engine.send(Command.Pause)
            }
            AudioManager.AUDIOFOCUS_LOSS_TRANSIENT, AudioManager.AUDIOFOCUS_LOSS_TRANSIENT_CAN_DUCK -> {
                // 来电、导航播报：先暂停（看视频时压低声音没有意义），回来接着放。
                if (playing) {
                    resumeOnGain = true
                    engine.send(Command.Pause)
                }
            }
            AudioManager.AUDIOFOCUS_GAIN -> {
                holdsFocus = true
                if (resumeOnGain) {
                    resumeOnGain = false
                    engine.send(Command.Play)
                }
            }
        }
    }

    private fun dropFocus() {
        if (holdsFocus) audio.abandonAudioFocusRequest(focus)
        holdsFocus = false
        if (noisyRegistered) {
            unregisterReceiver(noisy)
            noisyRegistered = false
        }
    }

    /** 媒体通知：番名、集名；上一话、播放 / 暂停、下一话。点一下回到播放页。 */
    private fun notification(state: State?): Notification {
        fun action(icon: Int, title: String, action: String) = Notification.Action.Builder(
            Icon.createWithResource(this, icon),
            title,
            PendingIntent.getService(this, action.hashCode(), Intent(this, PlaybackService::class.java).setAction(action), PendingIntent.FLAG_IMMUTABLE),
        ).build()
        return Notification.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_play)
            .setContentTitle(state?.playTitle.orEmpty())
            .setContentText(state?.playSubtitle.orEmpty())
            .setContentIntent(openPlayer())
            .setOngoing(playing)
            .setVisibility(Notification.VISIBILITY_PUBLIC)
            .addAction(action(R.drawable.ic_previous, "上一话", ACTION_PREVIOUS))
            .addAction(action(if (playing) R.drawable.ic_pause else R.drawable.ic_play, if (playing) "暂停" else "播放", ACTION_TOGGLE))
            .addAction(action(R.drawable.ic_next, "下一话", ACTION_NEXT))
            .setStyle(Notification.MediaStyle().setMediaSession(session.sessionToken).setShowActionsInCompactView(0, 1, 2))
            .build()
    }

    /** 点通知、锁屏上的卡片：回到播放页。 */
    private fun openPlayer(): PendingIntent = PendingIntent.getActivity(
        this,
        0,
        Intent(this, PlayerActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    companion object {
        private const val CHANNEL = "playback"
        private const val NOTIFICATION = 1
        private const val ACTION_TOGGLE = "toggle"
        private const val ACTION_NEXT = "next"
        private const val ACTION_PREVIOUS = "previous"

        /** 播放页打开时调：服务已经在跑就什么也不做。 */
        fun start(context: Context) {
            context.startForegroundService(Intent(context, PlaybackService::class.java))
        }
    }
}

"""用 UniFFI 生成的 Python 绑定驱动引擎，确认导出的接口在别的语言里照样能用：
命令能发进去，状态、播放器状态、要平台做的事、失败都能回调回来。

    cargo build -p nkuplay-ffi
    cargo run -p nkuplay-bindgen -- generate --library target/debug/nkuplay_ffi.dll --language python --out-dir target/bindings/python/nkuplay
    （再在 target/bindings/python/nkuplay 里放一个空的 __init__.py，和 target/debug/nkuplay_ffi.dll）
    python -I crates/nkuplay-ffi/tests/smoke.py target/bindings/python [视频文件]

给了视频文件时还会打开它，等播放器报“在播”，再关掉。数据放在临时文件夹里。
"""

import os
import pathlib
import queue
import sys
import tempfile

sys.path.insert(0, sys.argv[1])
# 生成的两个模块互相用相对导入，所以放在 `nkuplay` 包里。
from nkuplay import nkuplay_ffi as ffi  # noqa: E402
from nkuplay import nkuplay_protocol as protocol  # noqa: E402

WAIT = 10


class Ears(ffi.Listener):
    """把引擎回调的都放进队列，测试在主线程上等。"""

    def __init__(self):
        self.states = queue.Queue()
        self.playbacks = queue.Queue()
        self.effects = queue.Queue()
        self.failures = queue.Queue()

    def state(self, state):
        self.states.put(state)

    def playback(self, playback):
        self.playbacks.put(playback)

    def effect(self, effect):
        self.effects.put(effect)

    def failed(self, command, error):
        self.failures.put((command, error))


def until(items, wanted, what):
    """等到队列里来了 `wanted` 认的那一个。"""
    while True:
        try:
            item = items.get(timeout=WAIT)
        except queue.Empty:
            raise SystemExit(f"FAILED: waited {WAIT} s for {what}")
        if wanted(item):
            print(f"ok: {what}")
            return item


def main():
    folder = tempfile.mkdtemp(prefix="nkuplay-ffi-smoke-")
    ears = Ears()
    engine = ffi.Engine(
        os.path.join(folder, "cache"), os.path.join(folder, "data"), ears, None
    )
    until(ears.states, lambda s: not s.has_video, "the first state")

    engine.send(protocol.Command.SET_VOLUME(volume=0.25))
    until(ears.states, lambda s: s.volume_percent == 25, "volume 25%")
    engine.send_json('{"command":"toggle_mute"}')
    until(ears.states, lambda s: s.muted, "muted, from a JSON command")

    try:
        engine.send_json("{}")
        raise SystemExit("FAILED: a JSON object without a command was taken")
    except ffi.FfiError.BadCommand:
        print("ok: a bad JSON command is refused")

    engine.send(protocol.Command.SET_VOLUME(volume=float("nan")))
    command, error = until(
        ears.failures, lambda f: f[1].code == "invalid_volume", "a failed command"
    )
    assert isinstance(command, protocol.Command.SET_VOLUME), command

    if len(sys.argv) > 2:
        ffi.start_player()
        print(f"libmpv {ffi.player_version()}")
        url = pathlib.Path(sys.argv[2]).resolve().as_uri()
        engine.send(protocol.Command.OPEN_FILE(file=protocol.MediaSource(url=url)))
        until(ears.states, lambda s: s.has_video, "a video opened")
        until(
            ears.playbacks,
            lambda p: p.phase == protocol.PlayPhase.PLAYING,
            "the player plays",
        )
        engine.send(protocol.Command.CLOSE())
        until(
            ears.effects,
            lambda e: isinstance(e, protocol.Effect.FULLSCREEN) and not e.on,
            "leave full screen on close",
        )
        until(ears.states, lambda s: not s.has_video, "back from the player")

    engine.stop()
    print("ok: stopped")


main()

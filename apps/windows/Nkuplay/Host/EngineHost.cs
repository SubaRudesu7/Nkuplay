using Microsoft.UI.Dispatching;
using uniffi.nkuplay_ffi;
using uniffi.nkuplay_protocol;

namespace Nkuplay.Host;

/// <summary>
/// 界面这一头的引擎：把 Rust 引擎在它自己线程上的回调转到 UI 线程，记着最新的状态，
/// 界面要做什么就 <see cref="Send"/> 一条命令。
/// </summary>
internal sealed class EngineHost : Listener, IDisposable
{
    private readonly DispatcherQueue ui;
    private readonly uniffi.nkuplay_ffi.Engine engine;

    /// <summary>最新的状态；引擎交第一次之前为空。</summary>
    public State? State { get; private set; }

    /// <summary>播放器最后报的状态，和收到它的时刻（界面在两次之间自己往前推进度）。</summary>
    public Playback Playback { get; private set; } = new(PlayPhase.Idle, 0, null, false);
    public DateTime PlaybackAt { get; private set; } = DateTime.UtcNow;

    public event Action<State>? StateChanged;
    public event Action<Playback>? PlaybackChanged;
    public event Action<Effect>? EffectRequested;
    public event Action<Command, CommandError>? CommandFailed;

    public EngineHost(DispatcherQueue ui)
    {
        this.ui = ui;
        // 数据文件夹和安卓包名一致；以前（Bern 版起）叫 com.example.nkuplay，
        // 启动时整个搬过来，搬不动这次先接着用旧的。
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var data = NkuplayFfiMethods.MoveDataFolder(
            Path.Combine(local, "com.example.nkuplay"),
            Path.Combine(local, "io.github.subarudesu7.nkuplay"));
        // 令牌用 Windows 的凭据管理器（引擎自带），不另给存的地方。
        engine = new uniffi.nkuplay_ffi.Engine(Path.Combine(data, "Cache"), data, this, null);
    }

    /// <summary>排进一条命令，不等它执行。</summary>
    public void Send(Command command) => engine.Send(command);

    /// <summary>停下引擎：记下看到哪里、关掉播放器。窗口关闭时调用。</summary>
    public void Dispose()
    {
        stopped = true;
        engine.Stop();
        engine.Dispose();
    }

    /// <summary>引擎停了（窗口已经关了）。</summary>
    private bool stopped;

    /// <summary>
    /// 转到 UI 线程去做。引擎停了以后，排在队列里还没轮到的就不做了：那时窗口已经关了，
    /// 再去更新界面会抛异常，队列里的异常没人接，整个应用会被系统强行结束。
    /// </summary>
    private void Post(Action action) => ui.TryEnqueue(() =>
    {
        if (!stopped)
        {
            action();
        }
    });

    // ——下面四个在引擎线程上调用，转到 UI 线程再交出去——

    void Listener.State(State state) => Post(() =>
    {
        State = state;
        StateChanged?.Invoke(state);
    });

    void Listener.Playback(Playback playback) => Post(() =>
    {
        Playback = playback;
        PlaybackAt = DateTime.UtcNow;
        PlaybackChanged?.Invoke(playback);
    });

    void Listener.Effect(Effect effect) => Post(() => EffectRequested?.Invoke(effect));

    void Listener.Failed(Command command, CommandError error) =>
        Post(() => CommandFailed?.Invoke(command, error));
}

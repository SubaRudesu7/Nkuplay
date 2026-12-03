using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nkuplay.Host;
using uniffi.nkuplay_protocol;
using Windows.System;

namespace Nkuplay.Views;

/// <summary>
/// 手动匹配：弹弹play 认错了或认不出这个文件时，自己搜作品、选是哪一集。
/// 搜、选、确定都交给引擎（<c>SearchMatch</c>、<c>ChooseAnime</c>、<c>ChooseEpisode</c>、<c>ConfirmMatch</c>）。
/// </summary>
public sealed partial class MatchDialog : UserControl
{
    private EngineHost? engine;
    private State? state;
    private bool updating;
    private string shownAnimes = "";
    private string shownEpisodes = "";

    public MatchDialog()
    {
        InitializeComponent();
    }

    internal void Attach(EngineHost engine) => this.engine = engine;

    internal void Update(State state)
    {
        var opening = this.state?.MatchOpen != true && state.MatchOpen;
        this.state = state;
        Visibility = state.MatchOpen ? Visibility.Visible : Visibility.Collapsed;
        if (!state.MatchOpen)
        {
            return;
        }
        updating = true;
        if (opening)
        {
            // 引擎先按认出的作品名（或文件名猜的）搜了一遍，搜索框里也写上。
            Query.Text = state.DanmakuMatched ? state.DanmakuAnime : "";
            shownAnimes = shownEpisodes = "";
        }
        FileName.Text = state.MatchFile;
        Folder.IsOn = state.MatchFolder;
        Confirm.IsEnabled = state.MatchReady;
        Busy.Visibility = state.MatchBusy ? Visibility.Visible : Visibility.Collapsed;
        NoneFound.Visibility = !state.MatchBusy && state.MatchAnimes.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        updating = false;
        UpdateAnimes(state);
        UpdateEpisodes(state);
    }

    private void UpdateAnimes(State state)
    {
        var key = string.Join("\n", state.MatchAnimes.Select(a => $"{a.Id}|{a.Chosen}"));
        if (key == shownAnimes)
        {
            return;
        }
        shownAnimes = key;
        Animes.Children.Clear();
        foreach (var anime in state.MatchAnimes)
        {
            var id = anime.Id;
            var row = Row(anime.Chosen, Ui.Text(anime.Title), Ui.Secondary(anime.Note, 12));
            row.Click += (_, _) => engine?.Send(new Command.ChooseAnime(id));
            Animes.Children.Add(anime.Chosen ? new Border { Style = Ui.Style("SelectedRow"), Child = row } : row);
        }
    }

    private void UpdateEpisodes(State state)
    {
        var key = string.Join("\n", state.MatchEpisodes.Select(e => $"{e.Id}|{e.Chosen}"));
        if (key == shownEpisodes)
        {
            return;
        }
        shownEpisodes = key;
        Episodes.Children.Clear();
        UIElement? chosen = null;
        foreach (var episode in state.MatchEpisodes)
        {
            var id = episode.Id;
            var row = Row(episode.Chosen, Ui.Text(episode.Title), null);
            row.Click += (_, _) => engine?.Send(new Command.ChooseEpisode(id));
            UIElement item = episode.Chosen ? new Border { Style = Ui.Style("SelectedRow"), Child = row } : row;
            chosen ??= episode.Chosen ? item : null;
            Episodes.Children.Add(item);
        }
        // 选中的那一集滚到看得见的地方。
        if (chosen is FrameworkElement element)
        {
            DispatcherQueue.TryEnqueue(() => element.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5 }));
        }
    }

    /// <summary>一行：选中的前面一个勾，名字，右边灰字。</summary>
    private static Button Row(bool chosen, TextBlock title, TextBlock? note)
    {
        var grid = new Grid { ColumnSpacing = 10, Padding = new Thickness(6, 8, 10, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var check = Ui.Glyph("", 12);
        check.Opacity = chosen ? 1 : 0;
        Grid.SetColumn(title, 1);
        grid.Children.Add(check);
        grid.Children.Add(title);
        if (note is not null)
        {
            Grid.SetColumn(note, 2);
            grid.Children.Add(note);
        }
        return new Button { Style = Ui.Style("RowButton"), CornerRadius = new CornerRadius(6), Content = grid };
    }

    private void OnQueryKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && Query.Text.Trim() != "")
        {
            engine?.Send(new Command.SearchMatch(Query.Text.Trim()));
            e.Handled = true;
        }
    }

    private void OnFolderToggled(object sender, RoutedEventArgs e)
    {
        if (!updating && state is not null && Folder.IsOn != state.MatchFolder)
        {
            engine?.Send(new Command.SetMatchFolder(Folder.IsOn));
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => engine?.Send(new Command.CloseMatch());

    private void OnSkip(object sender, RoutedEventArgs e) => engine?.Send(new Command.SkipDanmaku());

    private void OnConfirm(object sender, RoutedEventArgs e) => engine?.Send(new Command.ConfirmMatch());

    /// <summary>点在压暗的地方：关掉。</summary>
    private void OnBackdropTapped(object sender, TappedRoutedEventArgs e) => engine?.Send(new Command.CloseMatch());

    /// <summary>点在对话框里面不算点在后面。</summary>
    private void OnCardTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    /// <summary>Esc 关掉。</summary>
    internal void Close() => engine?.Send(new Command.CloseMatch());
}

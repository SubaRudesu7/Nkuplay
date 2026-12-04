using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nkuplay.Host;
using uniffi.nkuplay_protocol;
using Windows.UI;

namespace Nkuplay.Views;

/// <summary>新番时间表页。数据（第几话、播了没有、还有几分钟）都是引擎算好的，这里只排版。</summary>
public sealed partial class ScheduleView : UserControl
{
    /// <summary>海报墙一张的大小，和效果图一样。</summary>
    private const double WallWidth = 248;
    private const double WallHeight = 351;
    /// <summary>右边窄栏列几部。</summary>
    private const int NextShown = 10;
    /// <summary>“未定”那一行叠几张海报。</summary>
    private const int Stacked = 6;

    private static readonly SolidColorBrush White = Brush(0xFF, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush Rule = Brush(0x1A, 0xFF, 0xFF, 0xFF);

    private EngineHost? engine;
    private Schedule? shown;
    /// <summary>海报墙上的海报地址；没变时不重铺。</summary>
    private List<string> wall = [];
    /// <summary>“未定”那几部展开着。</summary>
    private bool expanded;

    public ScheduleView()
    {
        InitializeComponent();
        Shadows.Drop(TitleShadowHost(), DayTitle, 16, 2, 0.35f);
    }

    internal void Attach(EngineHost engine) => this.engine = engine;

    /// <summary>“今天”大字的投影垫在它下面。</summary>
    private Border TitleShadowHost()
    {
        var host = new Border();
        TitleCell.Children.Insert(0, host);
        return host;
    }

    internal void Update(State state)
    {
        var schedule = state.Schedule;
        if (shown is not null && Same(shown, schedule))
        {
            return;
        }
        var dayChanged = shown?.Day != schedule.Day;
        shown = schedule;
        if (dayChanged)
        {
            expanded = false;
            ListScroller.ChangeView(null, 0, null, true);
        }
        ShowHeader(schedule);
        ShowDays(schedule);
        ShowRows(schedule);
        ShowNext(schedule);
        ShowWall(schedule);
    }

    /// <summary>生成的记录里列表是数组，按值比较要一项项比。</summary>
    private static bool Same(Schedule a, Schedule b) =>
        a.Day == b.Day && a.Today == b.Today && a.Month == b.Month && a.Date == b.Date
        && a.NowAt == b.NowAt && a.Now == b.Now && a.NextDay == b.NextDay
        && a.Rows.SequenceEqual(b.Rows) && a.Untimed.SequenceEqual(b.Untimed) && a.Next.SequenceEqual(b.Next);

    private static string DayName(Schedule schedule, Weekday day) => day == schedule.Today ? "今天" : Labels.Of(day);

    private void ShowHeader(Schedule schedule)
    {
        DateText.Text = $"{schedule.Month}月{schedule.Date}日 {Labels.Long(schedule.Day)}";
        DayTitle.Text = DayName(schedule, schedule.Day);
        // 只有今天说还有几部没播。
        CountText.Text = schedule.Day == schedule.Today && schedule.Upcoming > 0
            ? $"{schedule.Count} 部 · {schedule.Upcoming} 部未播"
            : $"{schedule.Count} 部";
    }

    private void ShowDays(Schedule schedule)
    {
        Days.Children.Clear();
        foreach (var chip in schedule.Days)
        {
            var button = new ToggleButton
            {
                Content = DayName(schedule, chip.Day),
                IsChecked = chip.On,
                Style = Ui.Style("DayPill"),
                FontWeight = chip.On ? FontWeights.SemiBold : FontWeights.Normal,
                Tag = chip.Day,
            };
            // 选中的白底按效果图是 92% 的白，字是 #1d1d1f。
            button.Resources["ToggleButtonBackgroundChecked"] = Brush(0xEB, 0xFF, 0xFF, 0xFF);
            button.Resources["ToggleButtonBackgroundCheckedPointerOver"] = Brush(0xD9, 0xFF, 0xFF, 0xFF);
            button.Resources["ToggleButtonBackgroundCheckedPressed"] = Brush(0xC0, 0xFF, 0xFF, 0xFF);
            button.Resources["ToggleButtonForegroundChecked"] = Brush(0xFF, 0x1D, 0x1D, 0x1F);
            button.Resources["ToggleButtonForegroundCheckedPointerOver"] = Brush(0xFF, 0x1D, 0x1D, 0x1F);
            button.Resources["ToggleButtonForegroundCheckedPressed"] = Brush(0xFF, 0x1D, 0x1D, 0x1F);
            button.Click += (_, _) =>
            {
                button.IsChecked = true;
                engine?.Send(new Command.ShowScheduleDay((Weekday)button.Tag));
            };
            Days.Children.Add(button);
        }
    }

    private void ShowRows(Schedule schedule)
    {
        Rows.Children.Clear();
        for (var i = 0; i < schedule.Rows.Length; i++)
        {
            if (i == schedule.NowAt)
            {
                Rows.Children.Add(NowLine(schedule.Now));
            }
            else if (i > 0)
            {
                Rows.Children.Add(Divider());
            }
            Rows.Children.Add(Row(schedule.Rows[i]));
        }
        if (schedule.NowAt == schedule.Rows.Length && schedule.Rows.Length > 0)
        {
            Rows.Children.Add(NowLine(schedule.Now));
        }
        if (schedule.Untimed.Length == 0)
        {
            return;
        }
        if (schedule.Rows.Length > 0 && schedule.NowAt != schedule.Rows.Length)
        {
            Rows.Children.Add(Divider());
        }
        Rows.Children.Add(Untimed(schedule.Untimed));
        if (expanded)
        {
            foreach (var anime in schedule.Untimed)
            {
                Rows.Children.Add(Divider());
                Rows.Children.Add(UntimedRow(anime));
            }
        }
    }

    /// <summary>一行：时间、海报、片名和“第 N 话”、右边的状态胶囊。播了的整行变淡。</summary>
    private Button Row(ScheduleRow row)
    {
        var grid = RowGrid(56, 14);
        grid.Children.Add(At(Time(row.Time, 16, 52, White), 0));
        grid.Children.Add(At(Poster(row.HasPoster ? row.Poster : null, 30, 42, 5), 1));
        var name = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(new TextBlock
        {
            Text = row.Title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (row.Episode > 0)
        {
            name.Children.Add(new TextBlock { Text = $"第 {row.Episode} 话", FontSize = 12, Foreground = Brush(0xAD, 0xFF, 0xFF, 0xFF) });
        }
        grid.Children.Add(At(name, 2));
        if (Status(row) is { } status)
        {
            grid.Children.Add(At(status, 3));
        }
        var button = Clickable(grid, row.Id, ListInset);
        button.Opacity = row.Aired ? 0.62 : 1;
        return button;
    }

    /// <summary>状态胶囊：播了是“✓ 已更新”，一天以内要播的是“50 分钟后”（最近一档蓝底）；再远的不写。</summary>
    private static Border? Status(ScheduleRow row)
    {
        if (row.Aired)
        {
            var aired = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            aired.Children.Add(new FontIcon { Glyph = "", FontSize = 10, Foreground = Brush(0x99, 0xFF, 0xFF, 0xFF) });
            aired.Children.Add(new TextBlock { Text = "已更新", FontSize = 13, FontWeight = FontWeights.Medium, Foreground = Brush(0x99, 0xFF, 0xFF, 0xFF) });
            return Capsule(aired, Brush(0x14, 0xFF, 0xFF, 0xFF));
        }
        if (row.MinutesLeft < 0 || row.MinutesLeft >= 24 * 60)
        {
            return null;
        }
        var text = new TextBlock { Text = Left(row.MinutesLeft), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = White };
        return Capsule(text, row.Soon ? Brush(0xD9, 0x00, 0x5F, 0xB8) : Brush(0x24, 0xFF, 0xFF, 0xFF));
    }

    /// <summary>“50 分钟后”“1 小时 20 分后”“2 小时后”。</summary>
    private static string Left(long minutes) => minutes < 60
        ? $"{minutes} 分钟后"
        : minutes % 60 == 0 ? $"{minutes / 60} 小时后" : $"{minutes / 60} 小时 {minutes % 60} 分后";

    private static Border Capsule(UIElement content, Brush background) => new()
    {
        Height = 28,
        Padding = new Thickness(14, 0, 14, 0),
        CornerRadius = new CornerRadius(14),
        Background = background,
        VerticalAlignment = VerticalAlignment.Center,
        Child = content is FrameworkElement element ? Centered(element) : content,
    };

    private static FrameworkElement Centered(FrameworkElement element)
    {
        element.VerticalAlignment = VerticalAlignment.Center;
        return element;
    }

    /// <summary>已播和未播之间的蓝线，标着现在几点。</summary>
    private static Grid NowLine(string now)
    {
        var line = new Grid { Height = 24 };
        line.Children.Add(new Border
        {
            Height = 2,
            CornerRadius = new CornerRadius(1),
            Background = Brush(0xFF, 0x4E, 0xA2, 0xFF),
            VerticalAlignment = VerticalAlignment.Center,
        });
        line.Children.Add(new Border
        {
            Margin = new Thickness(66, 0, 0, 0),
            Padding = new Thickness(9, 1, 9, 1),
            CornerRadius = new CornerRadius(9),
            Background = Brush(0xFF, 0x0A, 0x64, 0xC8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = now, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = White },
        });
        return line;
    }

    /// <summary>最后一行“未定”：叠放的海报、“9 部”、“展开 ⌄”。</summary>
    private Button Untimed(ShinAnime[] untimed)
    {
        var grid = RowGrid(56, 14);
        grid.Children.Add(At(Time("未定", 13, 52, Brush(0x99, 0xFF, 0xFF, 0xFF)), 0));
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Padding = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var anime in untimed.Take(Stacked))
        {
            stack.Children.Add(Avatar(anime));
        }
        var middle = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        middle.Children.Add(stack);
        middle.Children.Add(new TextBlock { Text = $"{untimed.Length} 部", FontSize = 13, Foreground = Brush(0xBF, 0xFF, 0xFF, 0xFF), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumnSpan(middle, 2);
        grid.Children.Add(At(middle, 1));
        var go = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        go.Children.Add(new TextBlock { Text = expanded ? "收起" : "展开", FontSize = 13, FontWeight = FontWeights.SemiBold });
        go.Children.Add(new FontIcon { Glyph = expanded ? "" : "", FontSize = 10 });
        grid.Children.Add(At(go, 3));
        var button = Spread(new Button { Style = Ui.Style("RowButton"), Content = grid }, ListInset);
        button.Click += (_, _) =>
        {
            expanded = !expanded;
            if (shown is not null)
            {
                ShowRows(shown);
            }
        };
        return button;
    }

    /// <summary>展开后时间未定的一部：没有时间和集数。</summary>
    private Button UntimedRow(ShinAnime anime)
    {
        var grid = RowGrid(56, 14);
        grid.Children.Add(At(Poster(anime.HasPoster ? anime.Poster : null, 30, 42, 5), 1));
        grid.Children.Add(At(new TextBlock
        {
            Text = anime.Title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        }, 2));
        return Clickable(grid, anime.Id, ListInset);
    }

    /// <summary>叠放的圆形海报头像，每张往左压 8，带一圈深色描边。</summary>
    private static Border Avatar(ShinAnime anime)
    {
        var picture = new ImageBrush { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top };
        if (anime.HasPoster && anime.Poster.Url != "")
        {
            picture.ImageSource = new BitmapImage(new Uri(anime.Poster.Url));
        }
        return new Border
        {
            Width = 32,
            Height = 32,
            Margin = new Thickness(-8, 0, 0, 0),
            CornerRadius = new CornerRadius(16),
            Background = Brush(0xE6, 0x28, 0x28, 0x28),
            Padding = new Thickness(2),
            Child = new Border { CornerRadius = new CornerRadius(14), Background = picture },
        };
    }

    private void ShowNext(Schedule schedule)
    {
        NextTitle.Text = schedule.NextDay == NextOf(schedule.Today) ? "明天" : DayName(schedule, schedule.NextDay);
        NextCount.Text = $"{schedule.Next.Length} 部";
        NextRows.Children.Clear();
        foreach (var anime in schedule.Next.Take(NextShown))
        {
            if (NextRows.Children.Count > 0)
            {
                NextRows.Children.Add(Divider());
            }
            var grid = RowGrid(50, 12);
            grid.ColumnDefinitions[0].Width = new GridLength(44);
            grid.ColumnDefinitions[3].Width = new GridLength(0);
            grid.Children.Add(At(Time(anime.Time == "" ? "未定" : anime.Time, 13, 44, Brush(0xCC, 0xFF, 0xFF, 0xFF)), 0));
            grid.Children.Add(At(Poster(anime.HasPoster ? anime.Poster : null, 26, 36, 4), 1));
            grid.Children.Add(At(new TextBlock
            {
                Text = anime.Title,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            }, 2));
            NextRows.Children.Add(Clickable(grid, anime.Id, NextInset));
        }
    }

    private static Weekday NextOf(Weekday day) => Weekday.Monday + (((int)day - (int)Weekday.Monday + 1) % 7);

    private void OnNextDay(object sender, RoutedEventArgs e)
    {
        if (shown is not null)
        {
            engine?.Send(new Command.ShowScheduleDay(shown.NextDay));
        }
    }

    /// <summary>海报墙：选中那天和后一天的海报按顺序铺满，不够就从头再铺。</summary>
    private void ShowWall(Schedule schedule)
    {
        var posters = schedule.Rows.Where(row => row.HasPoster).Select(row => row.Poster.Url)
            .Concat(schedule.Untimed.Concat(schedule.Next).Where(anime => anime.HasPoster).Select(anime => anime.Poster.Url))
            .Where(url => url != "")
            .ToList();
        if (posters.SequenceEqual(wall))
        {
            return;
        }
        wall = posters;
        LayWall();
    }

    private void LayWall()
    {
        Wall.Children.Clear();
        if (wall.Count == 0)
        {
            return;
        }
        // 窗口比效果图宽时，6 列一起放大，铺满宽度。
        var width = Math.Max(WallWidth, (Root.ActualWidth + 40) / 6);
        var height = width * WallHeight / WallWidth;
        var rows = (int)Math.Ceiling((Root.ActualHeight + 40) / height);
        for (var i = 0; i < 6 * Math.Max(rows, 1); i++)
        {
            var image = new Image
            {
                Width = width,
                Height = height,
                Stretch = Stretch.UniformToFill,
                Source = new BitmapImage(new Uri(wall[i % wall.Count])),
            };
            Canvas.SetLeft(image, i % 6 * width);
            Canvas.SetTop(image, i / 6 * height);
            Wall.Children.Add(image);
        }
    }

    private int laidRows;
    private double laidWidth;

    private void OnSized(object sender, SizeChangedEventArgs e)
    {
        // 列表最宽 880，窗口窄时和右边窄栏按比例让出来；列表往下最多到离底边 56，多了在里面滚。
        var available = e.NewSize.Width - 112 - 24;
        ListColumn.Width = new GridLength(Math.Max(0, Math.Min(880, available * 880 / 1304)));
        ListBox.MaxHeight = Math.Max(120, e.NewSize.Height - 290 - 56);
        var width = Math.Max(WallWidth, (e.NewSize.Width + 40) / 6);
        var rows = (int)Math.Ceiling((e.NewSize.Height + 40) / (width * WallHeight / WallWidth));
        if (rows != laidRows || Math.Abs(width - laidWidth) > 0.5)
        {
            laidRows = rows;
            laidWidth = width;
            LayWall();
        }
    }

    /// <summary>行的格子：时间、海报、片名、右边的胶囊，列之间空 <paramref name="gap"/>。</summary>
    private static Grid RowGrid(double height, double gap)
    {
        var grid = new Grid { Height = height, ColumnSpacing = gap };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        return grid;
    }

    private static FrameworkElement At(FrameworkElement element, int column)
    {
        Grid.SetColumn(element, column);
        return element;
    }

    private static TextBlock Time(string time, double size, double width, Brush foreground) => new()
    {
        Text = time,
        Width = width,
        FontSize = size,
        FontWeight = FontWeights.SemiBold,
        Foreground = foreground,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>小海报，带一点投影。</summary>
    private static FrameworkElement Poster(MediaSource? poster, double width, double height, double radius)
    {
        var picture = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(radius),
            Background = Brush(0x33, 0xFF, 0xFF, 0xFF),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (poster is not null && poster.Url != "")
        {
            picture.Background = new ImageBrush { Stretch = Stretch.UniformToFill, ImageSource = new BitmapImage(new Uri(poster.Url)) };
        }
        return Shadows.Under(picture, 6, 2, 0.3f);
    }

    /// <summary>行按钮的悬停、按下底色往左右各多出这么多（列表两边留白 22、右栏 20 以内），盖住整行、不贴着时间。</summary>
    private const double ListInset = 14, NextInset = 12;

    /// <summary>让行按钮往两边伸出 <paramref name="inset"/>，内容用同样的内边距放回原位；底色带圆角。</summary>
    private static Button Spread(Button button, double inset)
    {
        button.Margin = new Thickness(-inset, 0, -inset, 0);
        button.Padding = new Thickness(inset, 0, inset, 0);
        button.CornerRadius = new CornerRadius(8);
        return button;
    }

    private Button Clickable(Grid content, long id, double inset)
    {
        var button = Spread(new Button { Style = Ui.Style("RowButton"), Content = content }, inset);
        button.Click += (_, _) => engine?.Send(new Command.OpenAnime(id));
        return button;
    }

    private static Border Divider() => new() { Height = 1, Background = Rule };

    private static SolidColorBrush Brush(byte a, byte r, byte g, byte b) => new(Color.FromArgb(a, r, g, b));
}

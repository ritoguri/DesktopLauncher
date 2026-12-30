using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Serialization;
using Timer = System.Windows.Forms.Timer;

[assembly: System.Reflection.AssemblyTitle("WidgeTribe")]
[assembly: System.Reflection.AssemblyProduct("WidgeTribe")]
[assembly: System.Reflection.AssemblyCompany("RITONA")]

public class Entry
{
    public string Kind;
    public string Title;
    public string Target;
    public string StyleId;
    public int? ShortcutX;
    public int? ShortcutY;
    public int ShortcutWidth;
    public int ShortcutHeight;
    public DateTime When;
    public bool Done;
    public DateTime CompletedAtUtc;
    public bool Daily;
    public DateTime LastAlert;
    public bool AllDay;
    public bool Continues;
}

public class Appearance
{
    public int Background = Color.FromArgb(29, 25, 43).ToArgb();
    public int Surface = Color.FromArgb(46, 39, 64).ToArgb();
    public int Text = Color.White.ToArgb();
    public int Accent = Color.FromArgb(222, 197, 255).ToArgb();
    public int Shape = 0;
    public byte[] Wallpaper;
    public int WallpaperOpacity = 45;

    public Appearance Copy()
    {
        return (Appearance)MemberwiseClone();
    }
}

public class ButtonPlacement
{
    public string Id;
    public Rectangle Bounds;
    public bool ManuallyPlaced;
}

public partial class Launcher : Form
{
    private Appearance appearance = new Appearance();
    private Color Background { get { return Color.FromArgb(appearance.Background); } }
    private Color Surface { get { return Color.FromArgb(appearance.Surface); } }
    private Color Accent { get { return Color.FromArgb(appearance.Accent); } }
    private Color TextColor { get { return Color.FromArgb(appearance.Text); } }
    private readonly List<Button> themedButtons = new List<Button>();
    private bool editingAppearance;
    private byte[] displayedWallpaper;
    private Bitmap wallpaper;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    private static readonly CultureInfo Japanese = CultureInfo.GetCultureInfo("ja-JP");
    private readonly string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopLauncher", "entries.xml");
    private string AppearanceFile { get { return Path.Combine(Path.GetDirectoryName(file), "appearance.xml"); } }
    private List<Entry> entries = new List<Entry>();
    private readonly Label clock = new Label();
    private readonly Label date = new Label();
    private readonly Label key = new Label();
    private readonly Panel content = new Panel();
    private readonly Dictionary<Button, string> movableButtons = new Dictionary<Button, string>();
    private readonly Dictionary<Button, Action> restoreButtons = new Dictionary<Button, Action>();
    private List<ButtonPlacement> buttonPlacements;
    private string ButtonPlacementFile { get { return Path.Combine(Path.GetDirectoryName(file), "buttons.xml"); } }
    private readonly Panel paneMoveGrip = new Panel { Cursor = Cursors.SizeAll };
    private Point paneLocation;
    private Point paneDragLocation;
    private bool movingPane;
    private string PaneLocationFile { get { return Path.Combine(Path.GetDirectoryName(file), "pane-location.xml"); } }
    private readonly Panel paneGrip = new Panel { Cursor = Cursors.SizeNWSE, TabStop = false };
    private string PaneSizeFile { get { return Path.Combine(Path.GetDirectoryName(file), "pane-size.xml"); } }
    private Size paneSize;
    private Size paneDragSize;
    private Point paneDragStart;
    private bool resizingPane;
    private readonly Panel navigation = new Panel();
    private string NavigationFile { get { return Path.Combine(Path.GetDirectoryName(file), "navigation.xml"); } }
    private readonly ContextMenuStrip navigationMenu = new ContextMenuStrip();
    private readonly Panel dropGuide = new Panel { Visible = false };
    private Color dropGuideColor;
    private bool guideActive;
    private const string ShortcutSection = "ショートカット";
    private const int ShortcutWidth = 180;
    private const int ShortcutHeight = 45;
    private const int ShortcutGap = 6;
    private readonly Panel shortcutButtons = new Panel { AutoScroll = true };
    private readonly Button arrangeShortcuts;
    private bool arrangingShortcuts;
    private Button draggedShortcut;
    private Point dragStart;
    private bool resizingButton;
    private readonly ContextMenuStrip shortcutMenu = new ContextMenuStrip();
    private Button editButton;
    private Button deleteButton;
    private readonly ListBox list = new ListBox();
    private readonly Button googleSettings;
    private readonly Button googleRefresh;
    private readonly Label googleStatus = new Label();
    private Button nearClockAgenda;
    private DateTime nearClockAgendaDay = DateTime.MinValue;
    private string googleUrl = "";
    private string GoogleFile { get { return Path.Combine(Path.GetDirectoryName(file), "google-feed.dat"); } }
    private List<Entry> googleEntries = new List<Entry>();
    private DateTime nextGoogleRefresh;
    private int googleGeneration;
    private bool googleLoading;
    private readonly Button agendaRange;
    private readonly MonthCalendar monthCalendar = new MonthCalendar { MaxSelectionCount = 1 };
    private DateTime? selectedCalendarDate;
    private bool showPast;
    private DateTime agendaDate = DateTime.Today;
    private readonly NotifyIcon tray = new NotifyIcon();
    private readonly Timer timer = new Timer();
    private readonly string[] sections = { "TODO", "リマインダー", "メモ帳", "カレンダー", ShortcutSection };
    private string section = "TODO";
    private bool exiting;
    private bool alertOpen;
    private bool alertsPaused;
    private bool compact;
    private Size expandedSize;
    private Size compactSize;
    private Size expandedMinimum;
    private Size compactMinimum;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);

    [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
    private static extern void SHChangeNotify(uint evt, uint flags, string path, IntPtr unused);

    // Keep the implicit Windows taskbar identity stable by pinning the same exe path.
    private static void UpgradeTaskbarLinks(string exe)
    {
        try {
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            if(!Directory.Exists(dir)) return;
            Type type=Type.GetTypeFromProgID("WScript.Shell");
            if(type==null) return;
            object shell=Activator.CreateInstance(type);
            foreach(string fileName in Directory.GetFiles(dir,"*.lnk")) {
                try {
                    object link=type.InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,new object[]{fileName});
                    Type lt=link.GetType();
                    var get=System.Reflection.BindingFlags.GetProperty;
                    var set=System.Reflection.BindingFlags.SetProperty;
                    string target=(string)lt.InvokeMember("TargetPath",get,null,link,null);
                    if(String.IsNullOrEmpty(target) || !String.Equals(Path.GetDirectoryName(target),Path.GetDirectoryName(exe),StringComparison.OrdinalIgnoreCase)) continue;
                    if(!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(target),@"^(?:(?:DesktopLauncher|Consolidate)(?:-v[0-9]+)?\.exe|Start\.cmd)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                    if(!String.IsNullOrEmpty((string)lt.InvokeMember("Arguments",get,null,link,null))) continue;
                    lt.InvokeMember("TargetPath",set,null,link,new object[]{exe});
                    lt.InvokeMember("IconLocation",set,null,link,new object[]{exe+",0"});
                    lt.InvokeMember("Description",set,null,link,new object[]{"WidgeTribe"});
                    lt.InvokeMember("Save",System.Reflection.BindingFlags.InvokeMethod,null,link,null);
                    SHChangeNotify(0x2000,5,fileName,IntPtr.Zero);
                } catch(Exception e) { System.Diagnostics.Debug.WriteLine(e.Message); }
            }
        } catch(Exception e) { System.Diagnostics.Debug.WriteLine(e.Message); }
    }

    [STAThread]
    public static void Main()
    {
        string exe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WidgeTribe.exe");
        // Older updaters compile and start a versioned executable.
        if(!String.Equals(Application.ExecutablePath,exe,StringComparison.OrdinalIgnoreCase) &&
           System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(Application.ExecutablePath),
               @"^(DesktopLauncher|Consolidate)-v"+CurrentVersion+@"\.exe$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)
           && File.Exists(exe)) {
            try { System.Diagnostics.Process.Start(exe); return; }
            catch(System.ComponentModel.Win32Exception) { }
        }
        bool firstInstance;
        using (var mutex = new Mutex(true, "Local\\RinaDesktopLauncher", out firstInstance))
        {
            if (!firstInstance)
            {
                MessageBox.Show("すでに起動しています。通知領域のWidgeTribeのアイコン、または Ctrl + Alt + Space で開けます。");
                return;
            }
            if(File.Exists(exe)) UpgradeTaskbarLinks(exe);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Launcher());
        }
    }

    private Launcher()
    {
        Text = "WidgeTribe";
        string iconPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"App.ico");
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        if(File.Exists(iconPath)) {
            try { Icon = new System.Drawing.Icon(iconPath,32,32); }
            catch(ArgumentException) {} catch(IOException) {}
        }
        Font = new Font("Yu Gothic UI", 10);
        LoadAppearance();
        UpdateWallpaper();
        BackColor = Color.FromArgb(LayerAppearance().Background);
        ForeColor = TextColor;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        ClientSize = new Size(800, 600);
        expandedMinimum = new Size(650, 355);
        compactMinimum = new Size(459, 112);
        compactSize = compactMinimum;
        MinimumSize = expandedMinimum;
        buttonPlacements = ReadLayout(ButtonPlacementFile, new List<ButtonPlacement>());
        paneLocation = ReadLayout(PaneLocationFile, Point.Empty);
        AutoScaleMode = AutoScaleMode.Dpi;

        clock.SetBounds(22, 10, 300, 64);
        clock.Font = new Font("Segoe UI", 34, FontStyle.Regular);
        clock.ForeColor = Accent;
        date.SetBounds(27, 78, 280, 25);
        key.SetBounds(427, 79, 202, 22);
        key.TextAlign = ContentAlignment.MiddleRight;
        var collapse = MakeButton("時計だけ", 94);
        collapse.Location = new Point(310, 24);
        var pin = MakeButton("前面固定", 94);
        pin.Location = new Point(409, 24);
        var settings = MakeButton("外観設定", 88);
        settings.Location = new Point(508, 24);
        settings.Click += delegate { if (!arrangingShortcuts) EditAppearance(); };
        var hide = MakeButton("×", 32);
        hide.Location = new Point(601, 24);
        hide.AccessibleName = "通知領域にしまう";
        hide.Click += delegate { if (!arrangingShortcuts) Hide(); };
        collapse.Click += delegate {
            if (arrangingShortcuts) return;
            if (!compact)
            {
                foreach (var restore in restoreButtons.Values) restore();
                collapse.Size = pin.Size = new Size(94, 33);
                settings.Size = new Size(88, 33);
                hide.Size = new Size(32, 33);
                foreach (Button header in new[] { collapse, pin, settings, hide })
                    header.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            }
            if (compact) compactSize = ClientSize;
            else expandedSize = ClientSize;
            compact = !compact;
            if(layerBar!=null) layerBar.Visible=!compact;
            navigation.Visible = content.Visible = !compact;
            key.Visible = false;
            if (nearClockAgenda != null) nearClockAgenda.Visible = !compact;
            MinimumSize = compact ? new Size(compactMinimum.Width,compactSize.Height) : expandedMinimum;
            ClientSize = compact ? compactSize : expandedSize;
            ApplyClockSettings();
            collapse.Location = new Point(ClientSize.Width - (compact ? 204 : 340), compact ? 20 : 24);
            pin.Location = new Point(ClientSize.Width - (compact ? 204 : 241), compact ? 60 : 24);
            settings.Location = new Point(ClientSize.Width - (compact ? 105 : 142), compact ? 60 : 24);
            hide.Location = new Point(ClientSize.Width - 49, compact ? 20 : 24);
            UpdateFooter();
            collapse.Text = compact ? "一覧を開く" : "時計だけ";
            if (!compact)
            {
                ApplyButtonPlacements();
                RefreshList();
            }
        };
        pin.Click += delegate { if (arrangingShortcuts) return; TopMost = !TopMost; pin.Text = TopMost ? "固定解除" : "前面固定"; preferences.Pinned = TopMost; SavePreferences(); };
        clock.BackColor = date.BackColor = key.BackColor = Color.Transparent;
        content.BackColor = navigation.BackColor = Color.Transparent;
        Controls.AddRange(new Control[] { clock, date, key, collapse, pin, settings, hide, navigation, content });
        foreach (Control control in new Control[] { key, collapse, pin, settings, hide })
            control.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        MouseDown += DragWindow;
        SetupClockEditing();
        key.MouseDown += DragWindow;
        SizeChanged += delegate {
            ApplyShape();
            if (!compact && content.Visible) ApplyButtonPlacements();
            if(layerBar!=null) FitLayerBar();
            UpdateFooter();
            ApplyClockSettings();
            Invalidate(true);
        };
        Paint += delegate(object sender, PaintEventArgs e) {
            if (compact) return;
            using (var pen = new Pen(Accent))
                for (int length = 4; length <= 12; length += 4)
                    e.Graphics.DrawLine(pen, ClientSize.Width - 12 - length, ClientSize.Height - 12,
                        ClientSize.Width - 12, ClientSize.Height - 12 - length);
        };

        RegisterMovableButton(collapse, "clock-mode");
        RegisterMovableButton(pin, "pin");
        RegisterMovableButton(settings, "appearance");
        RegisterMovableButton(hide, "hide");
        SetupNearClockAgenda();
        ContextMenuStrip = navigationMenu;
        navigation.SetBounds(23, 112, 607, 45);
        navigationMenu.Items.Add("配置を変える", null, delegate { if (!compact) SetShortcutArrangement(!arrangingShortcuts); });
        navigation.ContextMenuStrip = navigationMenu;
        dropGuide.Paint += delegate(object sender, PaintEventArgs e) {
            using (var pen = new Pen(dropGuideColor, 2))
                e.Graphics.DrawRectangle(pen, 1, 1, dropGuide.Width - 3, dropGuide.Height - 3);
        };
        Rectangle[] navigationBounds = LoadNavigationBounds();
        int navigationIndex = 0;
        foreach (string sectionName in sections)
        {
            string name = sectionName;
            var button = MakeButton(name, 114);
            button.Bounds = navigationBounds[navigationIndex++];
            button.ContextMenuStrip = navigationMenu;
            button.Click += delegate {
                if (!arrangingShortcuts && section != name)
                {
                    showPast = false;
                    selectedCalendarDate = null;
                    if (name == "カレンダー") monthCalendar.SetDate(DateTime.Today);
                    section = name;
                    RefreshList(false);
                }
            };
            navigation.Controls.Add(button);
            RegisterMovableButton(button, "tab-" + name);
        }

        content.SetBounds(26, 164, ClientSize.Width - 52, ClientSize.Height - 184);
        list.SetBounds(0, 0, 598, 250);
        list.IntegralHeight = false;
        list.HorizontalScrollbar = true;
        list.BackColor = Surface;
        list.ForeColor = TextColor;
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = Math.Max(24, Font.Height + 8);
        list.DrawItem += DrawTodoRow;
        list.MouseClick += delegate(object sender, MouseEventArgs e) {
            if (arrangingShortcuts || section != "TODO" || e.Button != MouseButtons.Left || e.X > 32 || e.Clicks != 1) return;
            int index = list.IndexFromPoint(e.Location);
            if (index == ListBox.NoMatches) return;
            var row = list.Items[index] as Row;
            if (row != null && row.Entry.Kind == "TODO") ToggleTodo(row.Entry);
        };
        list.MouseDoubleClick += delegate(object sender, MouseEventArgs e) {
            if (section == "TODO" && e.X <= 32) return;
            if (!arrangingShortcuts) EditSelected();
        };
        var add = MakeButton("＋ 追加", 108);
        var edit = MakeButton("編集", 84);
        var done = MakeButton("完了／戻す", 106);
        var delete = MakeButton("削除", 84);
        editButton = edit;
        deleteButton = delete;
        add.Click += delegate {
            if (arrangingShortcuts || section == "メモ帳") return;
            if (section == ShortcutSection) EditShortcut(null);
            else EditEntry(null);
        };
        edit.Click += delegate { if (!arrangingShortcuts) EditSelected(); };
        done.Click += delegate {
            if (arrangingShortcuts) return;
            Entry item = Selected();
            if (item == null || item.Kind != "TODO") return;
            ToggleTodo(item);
        };
        delete.Click += delegate {
            if (arrangingShortcuts) return;
            Entry item = Selected();
            if (item != null && item.Kind != "Google") DeleteEntry(item);
        };
        var actions = new FlowLayoutPanel { WrapContents = false };
        actions.SetBounds(0, 260, 598, 44);
        googleSettings = MakeButton("Google連携", 110);
        googleRefresh = MakeButton("更新", 62);
        googleSettings.Click += delegate { if (!arrangingShortcuts) EditGoogle(); };
        googleRefresh.Click += delegate { if (!arrangingShortcuts) RefreshGoogle(); };
        agendaRange = MakeButton("過去の予定", 105);
        agendaRange.Click += delegate {
            if (arrangingShortcuts) return;
            showPast = !selectedCalendarDate.HasValue && !showPast;
            selectedCalendarDate = null;
            monthCalendar.SetDate(DateTime.Today);
            RefreshList(false);
        };
        monthCalendar.Location = Point.Empty;
        monthCalendar.DateSelected += delegate(object sender, DateRangeEventArgs e) {
            selectedCalendarDate = e.Start.Date;
            RefreshList(false);
        };
        arrangeShortcuts = MakeButton("配置を変える", 125);
        arrangeShortcuts.Click += delegate {
            if (!dropGuide.Visible) SetShortcutArrangement(!arrangingShortcuts);
        };
        Button[] actionButtons = { add, edit, done, delete, googleSettings, googleRefresh, agendaRange, arrangeShortcuts };
        string[] actionIds = { "add", "edit", "done", "delete", "google", "refresh", "agenda", "arrange" };
        actions.Controls.AddRange(actionButtons);
        for (int i = 0; i < actionButtons.Length; i++) RegisterMovableButton(actionButtons[i], actionIds[i]);
        googleStatus.SetBounds(0, 207, 598, 39);
        shortcutButtons.SetBounds(0, 0, 598, 250);

        shortcutMenu.Items.Add("編集", null, delegate {
            var item = MenuShortcut();
            if (item != null) EditShortcut(item);
        });
        shortcutMenu.Items.Add("削除", null, delegate {
            var item = MenuShortcut();
            if (item != null) DeleteEntry(item);
        });
        shortcutMenu.Items.Add("配置のみ削除", null, delegate {
            var item = MenuShortcut();
            if (item == null) return;
            int? oldX = item.ShortcutX, oldY = item.ShortcutY;
            item.ShortcutX = null; item.ShortcutY = null;
            if (Save()) RebuildShortcuts();
            else { item.ShortcutX = oldX; item.ShortcutY = oldY; }
        });
        paneSize = LoadPaneSize();
        paneGrip.Size = new Size(18, 16);
        paneGrip.AccessibleName = "一覧エリアのサイズ変更";
        paneGrip.Paint += delegate(object sender, PaintEventArgs e) {
            using (var pen = new Pen(Accent))
                for (int length = 4; length <= 12; length += 4)
                    e.Graphics.DrawLine(pen, paneGrip.Width - 3 - length, paneGrip.Height - 3,
                        paneGrip.Width - 3, paneGrip.Height - 3 - length);
        };
        paneGrip.MouseDown += delegate(object sender, MouseEventArgs e) {
            if (e.Button != MouseButtons.Left) return;
            paneDragStart = Cursor.Position;
            paneDragSize = new Size(paneGrip.Right - paneMoveGrip.Left, paneGrip.Top - list.Top);
            resizingPane = true;
            paneGrip.Capture = true;
        };
        paneGrip.MouseMove += delegate {
            if (resizingPane) LayoutPane(PaneDragSize());
        };
        paneGrip.MouseUp += delegate(object sender, MouseEventArgs e) {
            if (!resizingPane || e.Button != MouseButtons.Left) return;
            Size newSize = PaneDragSize();
            resizingPane = false;
            paneGrip.Capture = false;
            if (newSize != paneDragSize && WriteXml(PaneSizeFile, newSize)) paneSize = newSize;
            LayoutPane(paneSize);
        };
        paneGrip.MouseCaptureChanged += delegate {
            if (!resizingPane || paneGrip.Capture || !Control.MouseButtons.HasFlag(MouseButtons.Left)) return;
            resizingPane = false;
            LayoutPane(paneSize);
        };
        ConfigurePaneMoveGrip();
        content.Controls.AddRange(new Control[] { monthCalendar, list, shortcutButtons, googleStatus, actions, paneGrip, paneMoveGrip });
        SetupPlainMemo();
        SetupWeather();
        content.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        paneGrip.BringToFront();
        content.SizeChanged += delegate { LayoutPane(paneSize); };
        actions.Anchor = googleStatus.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        list.SelectedIndexChanged += delegate {
            Entry selected = Selected();
            edit.Enabled = delete.Enabled = arrangingShortcuts || (selected != null && selected.Kind != "Google");
            done.Enabled = arrangingShortcuts || (selected != null && selected.Kind == "TODO");
        };
        edit.Enabled = delete.Enabled = done.Enabled = false;
        navigation.Tag = done;
        ApplyButtonPlacements();

        tray.Icon = Icon;
        tray.Text = Text;
        tray.Visible = true;
        var menu = new ContextMenuStrip();
        menu.Items.Add("開く", null, delegate { Reveal(); });
        menu.Items.Add("外観設定", null, delegate { Reveal(); EditAppearance(); });
        menu.Items.Add("終了", null, delegate { exiting = true; Close(); });
        tray.ContextMenuStrip = menu;
        SetupExtras(menu, pin);
        SetupDesktop(menu);
        foreach(Control host in new Control[]{this,content,actions,navigation,shortcutButtons})
            host.Paint+=DrawPartShadows;
        menu.Items.Add("使い方・取扱説明書", null, delegate { Reveal(); ShowLauncherHelp(); });
        navigationMenu.Items.Add("このボタンの使い方", null, delegate { var b = navigationMenu.SourceControl as Button; string id; if (b != null && movableButtons.TryGetValue(b, out id)) ShowLauncherHelp(BaseId(id)); else ShowLauncherHelp(); });
        navigationMenu.Items.Add("取扱説明書", null, delegate { ShowLauncherHelp(); });
        ApplyButtonPlacements();
        tray.DoubleClick += delegate { Reveal(); };

        LoadEntries();
        MaintainCompletedTodos();
        RebuildShortcuts();
        try { googleUrl = GoogleCalendar.ReadUrl(GoogleFile); }
        catch (Exception) { googleStatus.Text = "Google連携の設定を読み込めませんでした。"; }
        if (googleStatus.Text.Length == 0) googleStatus.Text = "Googleカレンダー未連携";
        ApplyAppearance();
        RefreshList();
        Shown += delegate { if (googleUrl.Length != 0) RefreshGoogle(); };
        timer.Interval = 500;
        timer.Tick += delegate {
            UpdateClock();
            if (nearClockAgendaDay != DateTime.Today) UpdateNearClockAgenda();
            RefreshWeather();
            if (section == "カレンダー" && agendaDate != DateTime.Today) RefreshList(false);
            if (googleUrl.Length != 0 && !googleLoading && DateTime.UtcNow >= nextGoogleRefresh) RefreshGoogle();
            PollUpdateNotice();
            CheckShiftEndAlert();
            CheckAlerts();
            if (DateTime.UtcNow >= nextTodoMaintenanceUtc) MaintainCompletedTodos();
        };
        UpdateClock();
        timer.Start();
    }

    private Button MakeButton(string title, int width)
    {
        var button = new Button { Text = title, Width = width, Height = 33,
            FlatStyle = FlatStyle.Flat, BackColor = Surface, ForeColor = TextColor };
        themedButtons.Add(button);
        return button;
    }

    private void DragWindow(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, 0x00A1, new IntPtr(2), IntPtr.Zero);
    }

    private void ApplyShape()
    {
        Region previous = Region;
        int diameter = appearance.Shape == 1 ? 34 : appearance.Shape == 2 ? 68 : 0;
        diameter = Math.Min(diameter, Math.Min(Width, Height));
        if (diameter == 0)
        {
            Region = null;
        }
        else
        {
            using (var path = new GraphicsPath())
            {
                path.AddArc(0, 0, diameter, diameter, 180, 90);
                path.AddArc(Width - diameter, 0, diameter, diameter, 270, 90);
                path.AddArc(Width - diameter, Height - diameter, diameter, diameter, 0, 90);
                path.AddArc(0, Height - diameter, diameter, diameter, 90, 90);
                path.CloseFigure();
                Region = new Region(path);
            }
        }
        if (previous != null) previous.Dispose();
    }

    private static Color ReadableOn(Color color)
    {
        return 0.299 * color.R + 0.587 * color.G + 0.114 * color.B >= 145 ? Color.Black : Color.White;
    }

    private void ApplyNavigationColors()
    {
        foreach (Button button in movableButtons.Keys.Where(button => BaseId(movableButtons[button]).StartsWith("tab-", StringComparison.Ordinal)))
        {
            bool selected = button.Text == section;
            button.BackColor = selected ? Accent : Surface;
            button.ForeColor = selected ? ReadableOn(Accent) : TextColor;
            ApplyPart(button);
        }
    }

    private void ApplyAppearance()
    {
        ApplyTypography();
        BackColor = Color.FromArgb(LayerAppearance().Background);
        ForeColor = TextColor;
        date.ForeColor = key.ForeColor = TextColor;
        clock.ForeColor = Accent;
        ApplyClockSettings();
        list.BackColor = Surface;
        list.ForeColor = TextColor;
        memoInput.BackColor = Surface;
        memoInput.ForeColor = TextColor;
        weatherPanel.BackColor = Surface;
        weatherPanel.ForeColor = TextColor;
        foreach (Button button in themedButtons)
        {
            button.BackColor = Surface;
            button.ForeColor = TextColor;
            button.FlatAppearance.BorderColor = Accent;
        }
        ApplyNavigationColors();
        if(layerBar!=null) RebuildLayerBar();
        ApplyShape();
        ApplyParts();
        UpdateWallpaper();
        Invalidate(true);
    }

    private void UpdateWallpaper()
    {
        var effective=LayerAppearance();
        if (ReferenceEquals(displayedWallpaper, effective.Wallpaper)) return;
        Bitmap next = null;
        if (effective.Wallpaper != null)
        {
            try
            {
                using (var stream = new MemoryStream(effective.Wallpaper))
                using (var image = Image.FromStream(stream, true, true))
                    next = new Bitmap(image);
            }
            catch (ArgumentException) { }
            catch (System.Runtime.InteropServices.ExternalException) { }
        }
        if (wallpaper != null) wallpaper.Dispose();
        wallpaper = next;
        displayedWallpaper = effective.Wallpaper;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        if (wallpaper == null || LayerAppearance().WallpaperOpacity <= 0) return;
        Rectangle area = ClientRectangle;
        if (area.Width == 0 || area.Height == 0) return;

        double scale = Math.Max((double)area.Width / wallpaper.Width, (double)area.Height / wallpaper.Height);
        int width = (int)Math.Ceiling(wallpaper.Width * scale);
        int height = (int)Math.Ceiling(wallpaper.Height * scale);
        var destination = new Rectangle((area.Width - width) / 2, (area.Height - height) / 2, width, height);
        using (var attributes = new System.Drawing.Imaging.ImageAttributes())
        {
            var colors = new System.Drawing.Imaging.ColorMatrix {
                Matrix33 = Math.Min(100, LayerAppearance().WallpaperOpacity) / 100f
            };
            attributes.SetColorMatrix(colors);
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            e.Graphics.DrawImage(wallpaper, destination, 0, 0, wallpaper.Width, wallpaper.Height,
                GraphicsUnit.Pixel, attributes);
        }
    }

    private void ChooseWallpaper(Form dialog)
    {
        using (var picker = new OpenFileDialog { Filter = "画像 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
            CheckFileExists = true, RestoreDirectory = true })
        {
            if (picker.ShowDialog(dialog) != DialogResult.OK) return;
            try
            {
                using (var image = Image.FromFile(picker.FileName))
                using (var output = new MemoryStream())
                {
                    double scale = Math.Min(1.0, 1920.0 / Math.Max(image.Width, image.Height));
                    using (var resized = new Bitmap(Math.Max(1, (int)(image.Width * scale)),
                        Math.Max(1, (int)(image.Height * scale))))
                    {
                        using (var graphics = Graphics.FromImage(resized))
                        {
                            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            graphics.DrawImage(image, new Rectangle(0, 0, resized.Width, resized.Height));
                        }
                        resized.Save(output, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    appearance.Wallpaper = output.ToArray();
                }
                ApplyAppearance();
            }
            catch (Exception)
            {
                MessageBox.Show(dialog, "画像を読み込めませんでした。別のPNG、JPG、BMP画像を選んでください。");
            }
        }
    }

    private void LoadAppearance()
    {
        try
        {
            if (!File.Exists(AppearanceFile)) return;
            using (var stream = File.OpenRead(AppearanceFile))
                appearance = (Appearance)new XmlSerializer(typeof(Appearance)).Deserialize(stream);
        }
        catch (Exception)
        {
            appearance = new Appearance();
            MessageBox.Show("外観設定を読み込めなかったため、初期の外観で開きます。");
        }
    }

    private void EditAppearance()
    {
        if (mouseThrough) SetMouseThrough(false);
            if (editingAppearance) return;
        editingAppearance = true;
        Appearance original = appearance;
        appearance = appearance.Copy();
        try
        {
            using (var dialog = new Form { Text = "外観設定", Font = Font, TopMost = TopMost,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.Manual, ClientSize = new Size(340, 416) })
            {
                Rectangle work = Screen.FromControl(this).WorkingArea;
                int left = Right + 12;
                if (left + dialog.Width > work.Right) left = Left - dialog.Width - 12;
                if (left < work.Left) left = work.Right - dialog.Width;
                dialog.Location = new Point(left, Math.Max(work.Top, Math.Min(Top, work.Bottom - dialog.Height)));

                var shape = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList,
                    Bounds = new Rectangle(160, 19, 160, 29) };
                shape.Items.AddRange(new object[] { "四角", "角丸", "大きめの角丸" });
                shape.SelectedIndex = Math.Max(0, Math.Min(2, appearance.Shape));
                shape.SelectedIndexChanged += delegate { appearance.Shape = shape.SelectedIndex; ApplyShape(); };
                dialog.Controls.Add(new Label { Text = "ウィンドウの形", Bounds = new Rectangle(18, 23, 140, 24) });
                dialog.Controls.Add(shape);

                var background = AddColorSetting(dialog, "背景", 60, () => Background,
                    color => appearance.Background = color.ToArgb());
                var surface = AddColorSetting(dialog, "ボタン・一覧の背景", 103, () => Surface,
                    color => appearance.Surface = color.ToArgb());
                var text = AddColorSetting(dialog, "文字", 146, () => TextColor,
                    color => appearance.Text = color.ToArgb());
                var accent = AddColorSetting(dialog, "時計・強調色", 189, () => Accent,
                    color => appearance.Accent = color.ToArgb());
                var choose = new Button { Text = "画像を選ぶ", Bounds = new Rectangle(160, 233, 82, 32) };
                var remove = new Button { Text = "画像を外す", Bounds = new Rectangle(245, 233, 77, 32),
                    Enabled = appearance.Wallpaper != null };
                var opacity = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 25,
                    Value = Math.Max(0, Math.Min(100, appearance.WallpaperOpacity)),
                    Bounds = new Rectangle(153, 280, 125, 43) };
                var percent = new Label { Text = opacity.Value + "%", Bounds = new Rectangle(280, 282, 50, 24) };
                choose.Click += delegate {
                    ChooseWallpaper(dialog);
                    remove.Enabled = appearance.Wallpaper != null;
                };
                remove.Click += delegate {
                    appearance.Wallpaper = null;
                    remove.Enabled = false;
                    ApplyAppearance();
                };
                opacity.ValueChanged += delegate {
                    appearance.WallpaperOpacity = opacity.Value;
                    percent.Text = opacity.Value + "%";
                    Invalidate(true);
                };
                dialog.Controls.AddRange(new Control[] {
                    new Label { Text = "背景画像", Bounds = new Rectangle(18, 239, 140, 24) }, choose, remove,
                    new Label { Text = "画像の濃さ", Bounds = new Rectangle(18, 283, 140, 24) }, opacity, percent
                });
                var reset = new Button { Text = "初期設定に戻す", Bounds = new Rectangle(18, 360, 128, 34) };
                var save = new Button { Text = "保存", Bounds = new Rectangle(155, 360, 70, 34) };
                var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel,
                    Bounds = new Rectangle(230, 360, 90, 34) };
                reset.Click += delegate {
                    appearance = new Appearance();
                    remove.Enabled = false;
                    opacity.Value = appearance.WallpaperOpacity;
                    shape.SelectedIndex = appearance.Shape;
                    UpdateSwatch(background, Background);
                    UpdateSwatch(surface, Surface);
                    UpdateSwatch(text, TextColor);
                    UpdateSwatch(accent, Accent);
                    ApplyAppearance();
                };
                save.Click += delegate {
                    if (WriteXml(AppearanceFile, appearance)) dialog.DialogResult = DialogResult.OK;
                };
                dialog.Controls.AddRange(new Control[] { reset, save, cancel });
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;
                if (dialog.ShowDialog(this) == DialogResult.OK) original = appearance;
            }
        }
        finally
        {
            appearance = original;
            editingAppearance = false;
            ApplyAppearance();
        }
    }

    private Button AddColorSetting(Form dialog, string label, int top, Func<Color> read, Action<Color> write)
    {
        var button = new Button { FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(160, top, 160, 32) };
        UpdateSwatch(button, read());
        button.Click += delegate {
            using (var picker = new ColorDialog { Color = read(), FullOpen = true })
            {
                if (picker.ShowDialog(dialog) != DialogResult.OK) return;
                write(picker.Color);
                UpdateSwatch(button, picker.Color);
                ApplyAppearance();
            }
        };
        dialog.Controls.Add(new Label { Text = label, Bounds = new Rectangle(18, top + 5, 140, 24) });
        dialog.Controls.Add(button);
        return button;
    }

    private static void UpdateSwatch(Button button, Color color)
    {
        button.BackColor = color;
        button.ForeColor = ReadableOn(color);
        button.Text = String.Format("#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        bool registered = RegisterHotKey(Handle, 1, 0x4003, 0x20);
        key.Text = registered ? "Ctrl + Alt + Space" : "起動キー使用中・通知領域から開く";
        if (throughKey) throughKey = RegisterHotKey(Handle, 19, 0x4003, 0x4D);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterHotKey(Handle, 1); UnregisterHotKey(Handle,19);
        base.OnHandleDestroyed(e);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            parameters.Style |= 0x00040000; // WS_THICKFRAME enables native sizing.
            return parameters;
        }
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0083) // WM_NCCALCSIZE: draw our own border.
        {
            message.Result = IntPtr.Zero;
            return;
        }
        if (message.Msg == 0x0312 && message.WParam.ToInt32() == 19) { SetMouseThrough(false); return; }
        if (message.Msg == 0x0312 && message.WParam.ToInt32() == 1)
        {
            if (mouseThrough) SetMouseThrough(false);
            if (editingAppearance) return;
            if (Visible && WindowState == FormWindowState.Normal && ContainsFocus) Hide();
            else Reveal();
            return;
        }
        base.WndProc(ref message);
        if(message.Msg==0x007E && desktop!=null && IsHandleCreated)
            BeginInvoke(new MethodInvoker(RestoreDesktop));
        if (message.Msg == 0x0084 && message.Result == new IntPtr(1))
        {
            long position = message.LParam.ToInt64();
            var point = PointToClient(new Point((short)(position & 0xffff), (short)((position >> 16) & 0xffff)));
            const int edge = 10;
            const int corner = 32;
            bool left = point.X < edge;
            bool right = point.X >= ClientSize.Width - edge;
            bool top = point.Y < edge;
            bool bottom = point.Y >= ClientSize.Height - edge;
            int hit = 1;
            if (!compact && (top || bottom))
            {
                if (point.X < corner) hit = top ? 13 : 16;
                else if (point.X >= ClientSize.Width - corner) hit = top ? 14 : 17;
                else hit = top ? 12 : 15;
            }
            else if (!compact && (left || right) && (point.Y < corner || point.Y >= ClientSize.Height - corner))
                hit = point.Y < corner ? (left ? 13 : 14) : (left ? 16 : 17);
            else if (!compact && point.X >= ClientSize.Width - corner && point.Y >= ClientSize.Height - corner &&
                point.X + point.Y >= ClientSize.Width + ClientSize.Height - 40)
                hit = 17;
            else if (left || right) hit = left ? 10 : 11;
            message.Result = new IntPtr(hit);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        if (shiftAudioBusy && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            return;
        }
        timer.Stop();
        tray.Visible = false;
        tray.Dispose();
        shortcutMenu.Dispose();
        navigationMenu.Dispose();
        dropGuide.Dispose();
        if (wallpaper != null)
        {
            wallpaper.Dispose();
            wallpaper = null;
        }
    }

    private void Reveal()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void UpdateClock()
    {
        DateTime now = DateTime.Now;
        clock.Text = now.ToString("HH:mm:ss");
        date.Text = now.ToString("yyyy年 M月 d日（ddd）", Japanese);
    }

    private sealed class Row
    {
        public Entry Entry;
        public bool Agenda;
        public override string ToString()
        {
            if (Agenda)
            {
                string time = Entry.Kind == "TODO" ? "TODO" : Entry.AllDay ? "終日" :
                    Entry.Continues ? "継続" : Entry.When.ToString("HH:mm");
                string title = Entry.Kind == "TODO" ? (Entry.Done ? "✓ " : "○ ") + Entry.Title : Entry.Title;
                return Entry.When.ToString("yyyy/MM/dd（ddd）", Japanese) + "   " + time + "   " + title +
                    (Entry.Kind == "Google" ? "  [Google]" : "");
            }
            if (Entry.Kind == "Google")
                return (Entry.AllDay ? "終日" : Entry.Continues ? "継続" : Entry.When.ToString("HH:mm")) +
                    "   " + Entry.Title + "  [Google]";
            if (Entry.Kind == "TODO")
                return (Entry.Done ? "✓  " : "○  ") + Entry.Title + (Entry.When == DateTime.MinValue ? "" : "  ・ " + Entry.When.ToString("M/d"));
            string format = Entry.Kind == "カレンダー" || Entry.Daily ? "HH:mm" : "M/d HH:mm";
            bool finished = Entry.LastAlert != DateTime.MinValue && !Entry.Daily;
            return Entry.When.ToString(format) + "   " + Entry.Title + (Entry.Daily ? "  ・ 毎日" : finished ? "  ・ 通知済み" : "");
        }
    }

    private Entry Selected()
    {
        var row = list.SelectedItem as Row;
        return row == null ? null : row.Entry;
    }

    private void RefreshList(bool preservePosition = true)
    {
        UpdateNearClockAgenda();
        bool hasCalendar = section == "カレンダー";
        bool hasShortcuts = section == ShortcutSection;
        bool hasMemo = section == "メモ帳";
        memoInput.Visible = hasMemo;
        shortcutButtons.Visible = hasShortcuts;
        arrangeShortcuts.Visible = !hasCalendar;
        list.Visible = editButton.Visible = deleteButton.Visible = !hasShortcuts && !hasMemo;
        agendaDate = DateTime.Today;
        googleSettings.Visible = googleRefresh.Visible = googleStatus.Visible = agendaRange.Visible = hasCalendar;
        agendaRange.Text = selectedCalendarDate.HasValue || showPast ? "今日から先" : "過去の予定";
        googleRefresh.Enabled = arrangingShortcuts || (googleUrl.Length != 0 && !googleLoading);
        monthCalendar.Visible = weatherPanel.Visible = hasCalendar;
        if (!compact)
        {
            MinimumSize = hasCalendar
                ? new Size(expandedMinimum.Width, content.Top + monthCalendar.Height + 120 + footerSpace)
                : expandedMinimum;
            LayoutPane(paneSize);
        }
        ((Button)navigation.Tag).Visible = section == "TODO";
        ApplyNavigationColors();
        ApplyLayers();
        if (hasMemo) { memoInput.BringToFront(); paneGrip.BringToFront(); paneMoveGrip.BringToFront(); return; }
        if (hasShortcuts) return;
        Entry previous = preservePosition ? Selected() : null;
        int top = preservePosition && list.Items.Count > 0 ? list.TopIndex : 0;
        list.BeginUpdate();
        list.Items.Clear();
        IEnumerable<Entry> visible;
        if (hasCalendar)
        {
            var agenda = entries.Where(item => item.Kind == section ||
                (item.Kind == "TODO" && item.When != DateTime.MinValue)).Concat(googleEntries)
                .Where(item => selectedCalendarDate.HasValue ? item.When.Date == selectedCalendarDate.Value :
                    showPast ? item.When.Date < agendaDate : item.When.Date >= agendaDate);
            visible = showPast
                ? agenda.OrderByDescending(item => item.When.Date).ThenBy(item => item.When)
                : agenda.OrderBy(item => item.When);
        }
        else
        {
            visible = entries.Where(item => item.Kind == section).OrderBy(item => item.Done).ThenBy(item => item.When);
        }
        foreach (Entry item in visible)
        {
            int index = list.Items.Add(new Row { Entry = item, Agenda = hasCalendar });
            if (item == previous) list.SelectedIndex = index;
        }
        if (hasCalendar && list.Items.Count == 0)
            list.Items.Add(selectedCalendarDate.HasValue
                ? selectedCalendarDate.Value.ToString("M/d（ddd）", Japanese) + " の予定はありません"
                : showPast ? "過去の予定はありません" : "今日以降の予定はありません");
        if (list.Items.Count > 0) list.TopIndex = Math.Min(top, list.Items.Count - 1);
        list.EndUpdate();
    }

    private Size LoadPaneSize()
    {
        return ReadLayout(PaneSizeFile, Size.Empty);
    }

    private static T ReadLayout<T>(string path, T fallback)
    {
        try
        {
            if (File.Exists(path))
                using (var stream = File.OpenRead(path))
                    return (T)new XmlSerializer(typeof(T)).Deserialize(stream);
        }
        catch (IOException) { }
        catch (InvalidOperationException) { }
        return fallback;
    }

    private void ConfigurePaneMoveGrip()
    {
        paneMoveGrip.Size = new Size(18, 16);
        paneMoveGrip.AccessibleName = "一覧エリアを移動";
        paneMoveGrip.Paint += delegate(object sender, PaintEventArgs e) {
            using (var pen = new Pen(Accent))
            {
                e.Graphics.DrawLine(pen, 3, 8, 15, 8);
                e.Graphics.DrawLine(pen, 9, 2, 9, 14);
                e.Graphics.DrawLines(pen, new[] { new Point(6, 5), new Point(9, 2), new Point(12, 5) });
                e.Graphics.DrawLines(pen, new[] { new Point(6, 11), new Point(9, 14), new Point(12, 11) });
            }
        };
        paneMoveGrip.MouseDown += delegate(object sender, MouseEventArgs e) {
            if (e.Button != MouseButtons.Left) return;
            paneDragStart = Cursor.Position;
            paneDragLocation = new Point(paneMoveGrip.Left, list.Top);
            movingPane = true;
            paneMoveGrip.Capture = true;
        };
        paneMoveGrip.MouseMove += delegate {
            if (movingPane) ShowPlacementGuide(content, PaneTarget(paneSize), true);
        };
        paneMoveGrip.MouseUp += delegate(object sender, MouseEventArgs e) {
            if (!movingPane || e.Button != MouseButtons.Left) return;
            Point location = PaneTarget(paneSize).Location;
            movingPane = false;
            ClearPlacementGuide();
            paneMoveGrip.Capture = false;
            if (location != paneDragLocation && WriteXml(PaneLocationFile, location)) paneLocation = location;
            LayoutPane(paneSize);
        };
        paneMoveGrip.MouseCaptureChanged += delegate {
            if (!movingPane || paneMoveGrip.Capture) return;
            movingPane = false;
            ClearPlacementGuide();
            LayoutPane(paneSize);
        };
    }

    private Size PaneDragSize()
    {
        Point pointer = Cursor.Position;
        return FitPane(new Size(paneDragSize.Width + pointer.X - paneDragStart.X,
            paneDragSize.Height + pointer.Y - paneDragStart.Y), false);
    }

    private Size FitPane(Size requested, bool fillAvailable)
    {
        bool calendar = section == "カレンダー";
        int maxWidth = Math.Max(0, content.ClientSize.Width);
        int maxHeight = Math.Max(0, content.ClientSize.Height - (calendar ? 100 : 51) - paneGrip.Height);
        if (!fillAvailable)
        {
            maxWidth -= paneMoveGrip.Left;
            maxHeight -= monthCalendar.Top;
        }
        int minWidth = Math.Min(maxWidth, calendar ? monthCalendar.Width + (weatherLocation == null ? 140 : 245) : 200);
        int minHeight = Math.Min(maxHeight, calendar ? monthCalendar.Height : 65);
        if (fillAvailable && requested.IsEmpty) return new Size(maxWidth, maxHeight);
        return new Size(Math.Max(minWidth, Math.Min(requested.Width, maxWidth)),
            Math.Max(minHeight, Math.Min(requested.Height, maxHeight)));
    }

    private void LayoutPane(Size requested)
    {
        if (compact) return;
        Size size = FitPane(requested, true);
        Size limit = FitPane(Size.Empty, true);
        Point requestedLocation = paneLocation;
        if (movingPane)
        {
            Point pointer = Cursor.Position;
            requestedLocation = new Point(paneDragLocation.X + pointer.X - paneDragStart.X,
                paneDragLocation.Y + pointer.Y - paneDragStart.Y);
        }
        var location = new Point(Math.Max(0, Math.Min(requestedLocation.X, limit.Width - size.Width)),
            Math.Max(0, Math.Min(requestedLocation.Y, limit.Height - size.Height)));
        int inset = section == "カレンダー" ? monthCalendar.Width + 12 : 0;
        monthCalendar.Location = location;
        int weatherHeight = 0;
        int listWidth = Math.Max(0, size.Width - inset);
        if (inset > 0)
        {
            weatherHeight = WeatherPanelHeight;
            weatherPanel.SetBounds(location.X + inset, location.Y, listWidth, weatherHeight - 4);
            weatherLocationButton.Width = Math.Min(200, listWidth);
        }
        list.SetBounds(location.X + inset, location.Y + weatherHeight, listWidth, Math.Max(0, size.Height - weatherHeight));
        shortcutButtons.Bounds = new Rectangle(location, size);
        memoInput.Bounds = new Rectangle(location, size);
        paneMoveGrip.Location = new Point(location.X, location.Y + size.Height);
        paneGrip.Location = new Point(location.X + Math.Max(0, size.Width - paneGrip.Width), paneMoveGrip.Top);
    }

    private Entry MenuShortcut()
    {
        var button = shortcutMenu.SourceControl as Button;
        return button == null ? null : button.Tag as Entry;
    }

    private void DeleteEntry(Entry item)
    {
        if (MessageBox.Show(this, "「" + item.Title + "」を削除しますか？", Text,
            MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        int index = entries.IndexOf(item);
        entries.RemoveAt(index);
        if (!Save()) entries.Insert(index, item);
        if (item.Kind == ShortcutSection) RebuildShortcuts();
        else RefreshList();
    }

    private void RebuildShortcuts()
    {
        Point previousScroll = shortcutButtons.AutoScrollPosition;
        shortcutButtons.SuspendLayout();
        shortcutButtons.AutoScrollPosition = Point.Empty;
        while (shortcutButtons.Controls.Count != 0)
        {
            Control control = shortcutButtons.Controls[0];
            shortcutButtons.Controls.RemoveAt(0);
            var button = control as Button;
            if (button != null) themedButtons.Remove(button);
            control.Dispose();
        }

        var shortcuts = entries.Where(entry => entry.Kind == ShortcutSection).ToList();
        var occupied = shortcuts.Where(item => item.ShortcutX.HasValue && item.ShortcutY.HasValue)
            .Select(StoredShortcutBounds)
            .ToList();
        int slot = 0;
        foreach (Entry item in shortcuts)
        {
            Rectangle bounds;
            if (item.ShortcutX.HasValue && item.ShortcutY.HasValue)
            {
                bounds = StoredShortcutBounds(item);
            }
            else
            {
                do
                {
                    bounds = new Rectangle(
                        3 + slot % 3 * (ShortcutWidth + ShortcutGap),
                        3 + slot / 3 * (ShortcutHeight + ShortcutGap),
                        ShortcutWidth, ShortcutHeight);
                    slot++;
                } while (occupied.Any(rectangle => rectangle.IntersectsWith(bounds)));
            }
            var button = MakeButton(item.Title, ShortcutWidth);
            helpTips.SetToolTip(button, "登録したファイル・アプリ・URLを開きます。右クリックで編集・削除できます。");
            button.Bounds = bounds;
            button.AutoEllipsis = true;
            button.Tag = item;
            button.ContextMenuStrip = shortcutMenu;
            button.FlatAppearance.BorderColor = Accent;
            button.Cursor = arrangingShortcuts ? Cursors.SizeAll : Cursors.Default;
            button.Click += delegate { if (!arrangingShortcuts) OpenShortcut(item); };
            EnablePlacement(button);
            shortcutButtons.Controls.Add(button);
            ApplyPart(button);
        }
        if (shortcutButtons.Controls.Count == 0)
            shortcutButtons.Controls.Add(new Label { Text = "「＋ 追加」でアプリやサイトを登録できます。", AutoSize = true });
        shortcutButtons.ResumeLayout();
        shortcutButtons.AutoScrollPosition = new Point(-previousScroll.X, -previousScroll.Y);
    }

    private void SetShortcutArrangement(bool enabled)
    {
        arrangingShortcuts = enabled;
        clock.Cursor = date.Cursor = enabled ? Cursors.SizeAll : Cursors.Default;
        arrangeShortcuts.Text = enabled ? "配置を確定" : "配置を変える";
        navigationMenu.Items[0].Text = arrangeShortcuts.Text;
        foreach (Button button in movableButtons.Keys.Concat(shortcutButtons.Controls.OfType<Button>()))
        {
            button.Cursor = enabled ? Cursors.SizeAll : Cursors.Default;
            button.Invalidate();
        }
        if (enabled)
        {
            editButton.Enabled = deleteButton.Enabled = googleRefresh.Enabled = true;
            ((Button)navigation.Tag).Enabled = true;
        }
        else
        {
            ClearPlacementGuide();
            Entry selected = Selected();
            editButton.Enabled = deleteButton.Enabled = selected != null && selected.Kind != "Google";
            ((Button)navigation.Tag).Enabled = selected != null && selected.Kind == "TODO";
            googleRefresh.Enabled = arrangingShortcuts || (googleUrl.Length != 0 && !googleLoading);
        }
    }

    private static Rectangle StoredShortcutBounds(Entry item)
    {
        return new Rectangle(item.ShortcutX.Value, item.ShortcutY.Value,
            item.ShortcutWidth > 0 ? item.ShortcutWidth : ShortcutWidth,
            item.ShortcutHeight > 0 ? item.ShortcutHeight : ShortcutHeight);
    }

    private Rectangle[] LoadNavigationBounds()
    {
        try
        {
            if (File.Exists(NavigationFile))
            {
                using (var stream = File.OpenRead(NavigationFile))
                {
                    try
                    {
                        var bounds = (Rectangle[])new XmlSerializer(typeof(Rectangle[])).Deserialize(stream);
                        if (bounds.Length == sections.Length) return bounds;
                    }
                    catch (InvalidOperationException)
                    {
                        stream.Position = 0;
                        var positions = (Point[])new XmlSerializer(typeof(Point[])).Deserialize(stream);
                        if (positions.Length == sections.Length)
                            return positions.Select(point => new Rectangle(point, new Size(114, 33))).ToArray();
                    }
                }
            }
        }
        catch (IOException) { }
        catch (InvalidOperationException) { }
        return sections.Select((name, index) => new Rectangle(3 + index * 120, 3, 114, 33)).ToArray();
    }

    private void EnablePlacement(Button button)
    {
        button.Paint += delegate(object sender, PaintEventArgs e) {
            if (!arrangingShortcuts) return;
            using (var pen = new Pen(button.ForeColor))
                for (int length = 4; length <= 10; length += 3)
                    e.Graphics.DrawLine(pen, button.Width - 3 - length, button.Height - 3,
                        button.Width - 3, button.Height - 3 - length);
        };
        button.MouseDown += delegate(object sender, MouseEventArgs e) {
            if (!arrangingShortcuts || e.Button != MouseButtons.Left || !CanEditLayer(button)) return;
            dragStart = e.Location;
            resizingButton = IsResizeCorner(button, e.Location);
            draggedShortcut = button;
            button.Capture = true;
        };
        button.MouseMove += delegate(object sender, MouseEventArgs e) {
            if (draggedShortcut != button || e.Button != MouseButtons.Left)
            {
                if (arrangingShortcuts)
                    button.Cursor = IsResizeCorner(button, e.Location) ? Cursors.SizeNWSE : Cursors.SizeAll;
                return;
            }
            Size threshold = SystemInformation.DragSize;
            if (!guideActive && Math.Abs(e.X - dragStart.X) < threshold.Width / 2 &&
                Math.Abs(e.Y - dragStart.Y) < threshold.Height / 2) return;
            Rectangle bounds;
            Button swap;
            bool allowed = GetPlacement(button, out bounds, out swap);
            ShowPlacementGuide(movableButtons.ContainsKey(button) ? this : button.Parent, bounds, allowed);
        };
        button.MouseUp += delegate(object sender, MouseEventArgs e) {
            if (draggedShortcut != button || e.Button != MouseButtons.Left) return;
            Rectangle bounds;
            Button swap;
            if (!dropGuide.Visible)
            {
                ClearPlacementGuide();
                return;
            }
            bool canMove = GetPlacement(button, out bounds, out swap);
            ClearPlacementGuide();
            if (!canMove) return;
            if (movableButtons.ContainsKey(button)) SaveButtonPlacement(button, bounds, swap);
            else SaveShortcutPosition(button, bounds);
        };
        button.MouseCaptureChanged += delegate {
            if (draggedShortcut == button && !button.Capture &&
                Control.MouseButtons.HasFlag(MouseButtons.Left)) ClearPlacementGuide();
        };
    }

    private static bool IsResizeCorner(Button button, Point point)
    {
        return point.X >= button.Width - 12 && point.Y >= button.Height - 12;
    }

    private void ShowPlacementGuide(Control parent, Rectangle bounds, bool allowed)
    {
        if (bounds.Width < 1 || bounds.Height < 1) return;
        dropGuideColor = allowed ? Color.MediumSpringGreen : Color.LightCoral;
        dropGuide.Parent = parent;
        dropGuide.Bounds = bounds;
        Region previous = dropGuide.Region;
        Region outline = new Region(new Rectangle(Point.Empty, bounds.Size));
        if (bounds.Width > 8 && bounds.Height > 8)
            outline.Exclude(new Rectangle(4, 4, bounds.Width - 8, bounds.Height - 8));
        dropGuide.Region = outline;
        if (previous != null) previous.Dispose();
        dropGuide.BackColor = dropGuideColor;
        dropGuide.BringToFront();
        dropGuide.Show();
        guideActive = true;
        dropGuide.Invalidate();
    }

    private void ClearPlacementGuide()
    {
        draggedShortcut = null;
        guideActive = false;
        dropGuide.Hide();
        dropGuide.Parent = null;
    }

    private bool GetPlacement(Button button, out Rectangle bounds, out Button swap)
    {
        bool global = movableButtons.ContainsKey(button);
        Control panel = global ? this : button.Parent;
        Rectangle original = PanelBounds(button, panel);
        Point pointer = panel.PointToClient(Cursor.Position);
        var origin = new Point(
            Math.Max(0, Math.Min(pointer.X - dragStart.X, panel.ClientSize.Width - button.Width)),
            Math.Max(0, Math.Min(pointer.Y - dragStart.Y, panel.ClientSize.Height - button.Height)));
        bounds = new Rectangle(origin, button.Size);
        if (resizingButton)
        {
            Point initialPointer = new Point(original.Left + dragStart.X, original.Top + dragStart.Y);
            int width = Math.Max(55, button.Width + pointer.X - initialPointer.X);
            int height = Math.Max(24, button.Height + pointer.Y - initialPointer.Y);
            bounds = new Rectangle(original.Left, original.Top,
                Math.Min(width, panel.ClientSize.Width - original.Left),
                Math.Min(height, panel.ClientSize.Height - original.Top));
        }
        if(global && !resizingButton && preferences.Snap) bounds=SnapBounds(button,bounds);
        Rectangle candidate = bounds;
        IEnumerable<Button> candidates = global ? (IEnumerable<Button>)movableButtons.Keys : panel.Controls.OfType<Button>();
        var otherButtons = candidates.Where(other => other != button && other.Visible).ToList();
        swap = null;
        if (!panel.ClientRectangle.Contains(pointer) || bounds.Width < 55 || bounds.Height < 24) return false;
        if (global && !resizingButton)
        {
            swap = otherButtons.FirstOrDefault(other => SameLayer(button, other) && other.Size == button.Size && PanelBounds(other, panel).Contains(pointer));
            if (swap != null)
            {
                bounds = PanelBounds(swap, panel);
                return true;
            }
        }
        return !otherButtons.Any(other => SameLayer(button, other) && PanelBounds(other, panel).IntersectsWith(candidate));
    }

    private static Rectangle PanelBounds(Button button, Control panel)
    {
        Point origin = panel.PointToClient(button.PointToScreen(Point.Empty));
        return new Rectangle(origin, button.Size);
    }

    private void RegisterMovableButton(Button button, string id)
    {
        movableButtons.Add(button, id);
        helpTips.SetToolTip(button, HelpFor(BaseId(id)));
        button.ContextMenuStrip = navigationMenu;
        EnablePlacement(button);
        Control parent = button.Parent;

        int index = parent.Controls.GetChildIndex(button);
        Rectangle original = button.Bounds;
        restoreButtons.Add(button, delegate {
            bool visible = button.Visible;
            button.Parent = parent;
            parent.Controls.SetChildIndex(button, Math.Min(index, parent.Controls.Count - 1));
            button.Bounds = original;
            button.Visible = visible;
        });
    }

    private void ApplyButtonPlacements()
    {
        if (compact || buttonPlacements == null) return;
        if (buttonPlacements.RemoveAll(saved => (IsPanelManagedId(saved.Id) && !saved.ManuallyPlaced) ||
            (saved.Id.StartsWith("copy-", StringComparison.Ordinal) && IsCopyBlockedId(saved.Id))) > 0)
            WriteXml(ButtonPlacementFile, buttonPlacements);
        foreach (var item in movableButtons)
        {
            Button button = item.Key;
            ButtonPlacement placement = buttonPlacements.Find(saved => saved.Id == item.Value);
            if (placement == null) continue;
            button.Parent = this;
            button.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            Rectangle bounds = placement.Bounds;
            bounds.X = Math.Max(0, Math.Min(bounds.X, ClientSize.Width - bounds.Width));
            bounds.Y = Math.Max(0, Math.Min(bounds.Y, ClientSize.Height - bounds.Height));
            button.Bounds = bounds;
            button.BringToFront();
        }
        if(layerBar!=null) layerBar.BringToFront();
    }

    private void SaveButtonPlacement(Button button, Rectangle bounds, Button swap)
    {
        if (compact) return;
        string id = movableButtons[button];
        string swapId = swap == null ? null : movableButtons[swap];
        var next = buttonPlacements.Where(saved => saved.Id != id && saved.Id != swapId).ToList();
        next.Add(new ButtonPlacement { Id = id, Bounds = bounds, ManuallyPlaced = true });
        if (swap != null)
            next.Add(new ButtonPlacement { Id = swapId, Bounds = PanelBounds(button, this), ManuallyPlaced = true });
        if (!WriteXml(ButtonPlacementFile, next)) return;
        buttonPlacements = next;
        ApplyButtonPlacements();
        ApplyLayers();
    }

    private void SaveShortcutPosition(Button button, Rectangle bounds)
    {
        Point scroll = shortcutButtons.AutoScrollPosition;
        var resized = (Entry)button.Tag;
        Size previousSize = new Size(resized.ShortcutWidth, resized.ShortcutHeight);
        resized.ShortcutWidth = bounds.Width;
        resized.ShortcutHeight = bounds.Height;
        var previousPositions = shortcutButtons.Controls.OfType<Button>().Select(shortcut => {
            var entry = (Entry)shortcut.Tag;
            return new { Button = shortcut, Entry = entry, X = entry.ShortcutX, Y = entry.ShortcutY };
        }).ToList();
        foreach (var previous in previousPositions)
        {
            Point position = previous.Button == button ? bounds.Location : previous.Button.Location;
            previous.Entry.ShortcutX = position.X - scroll.X;
            previous.Entry.ShortcutY = position.Y - scroll.Y;
        }
        if (WriteXml(file, entries))
        {
            button.Bounds = bounds;
            return;
        }
        resized.ShortcutWidth = previousSize.Width;
        resized.ShortcutHeight = previousSize.Height;
        foreach (var previous in previousPositions)
        {
            previous.Entry.ShortcutX = previous.X;
            previous.Entry.ShortcutY = previous.Y;
        }
    }

    private static bool IsWebsite(string target)
    {
        Uri uri;
        return Uri.TryCreate(target, UriKind.Absolute, out uri) && uri.Host.Length > 0 &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private static bool IsAppFile(string target)
    {
        if (!File.Exists(target) || !Path.IsPathRooted(target)) return false;
        string extension = Path.GetExtension(target);
        return extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase);
    }

    private void OpenShortcut(Entry item)
    {
        if (!IsWebsite(item.Target) && !IsAppFile(item.Target))
        {
            MessageBox.Show(this, "起動先が見つかりません。ボタンを右クリックして「編集」から設定し直してください。");
            return;
        }
        try
        {
            using (var process = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo { FileName = item.Target, UseShellExecute = true,
                    WorkingDirectory = IsWebsite(item.Target) ? "" : Path.GetDirectoryName(item.Target) }))
            { }
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            MessageBox.Show(this, "ショートカットを開けませんでした。\n" + error.Message);
        }
        catch (InvalidOperationException)
        {
            MessageBox.Show(this, "ショートカットを開けませんでした。起動先を確認してください。");
        }
    }

    private void EditShortcut(Entry existing)
    {
        using (var dialog = new Form { Text = existing == null ? "ショートカットを追加" : "ショートカットを編集",
            Font = Font, TopMost = TopMost, StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            ClientSize = new Size(470, 224) })
        {
            var title = new TextBox { Bounds = new Rectangle(16, 37, 437, 27), MaxLength = 120,
                Text = existing == null ? "" : existing.Title };
            var target = new TextBox { Bounds = new Rectangle(16, 103, 321, 27),
                Text = existing == null ? "" : existing.Target };
            var browse = new Button { Text = "アプリを選ぶ", Bounds = new Rectangle(345, 100, 108, 31) };
            var save = new Button { Text = "保存", Bounds = new Rectangle(250, 174, 90, 32) };
            var cancel = new Button { Text = "キャンセル", Bounds = new Rectangle(349, 174, 104, 32),
                DialogResult = DialogResult.Cancel };
            browse.Click += delegate {
                using (var picker = new OpenFileDialog { Filter = "アプリ・ショートカット (*.exe;*.lnk)|*.exe;*.lnk",
                    CheckFileExists = true, DereferenceLinks = false, RestoreDirectory = true })
                {
                    if (picker.ShowDialog(dialog) != DialogResult.OK) return;
                    target.Text = picker.FileName;
                    if (title.Text.Trim().Length == 0) title.Text = Path.GetFileNameWithoutExtension(picker.FileName);
                }
            };
            save.Click += delegate {
                string name = title.Text.Trim();
                string value = target.Text.Trim().Trim('"').Trim();
                if (name.Length == 0 || (!IsWebsite(value) && !IsAppFile(value)))
                {
                    MessageBox.Show(dialog, "ボタン名を入力し、サイトのURLを貼るか、起動するアプリを選んでください。");
                    return;
                }
                var item = new Entry { Kind = ShortcutSection, Title = name, Target = value,
                    StyleId = existing == null ? null : existing.StyleId,
                    ShortcutX = existing == null ? null : existing.ShortcutX,
                    ShortcutY = existing == null ? null : existing.ShortcutY,
                    ShortcutWidth = existing == null ? 0 : existing.ShortcutWidth,
                    ShortcutHeight = existing == null ? 0 : existing.ShortcutHeight };
                int index = existing == null ? entries.Count : entries.IndexOf(existing);
                if (existing == null) entries.Add(item);
                else entries[index] = item;
                if (Save()) dialog.DialogResult = DialogResult.OK;
                else if (existing == null) entries.RemoveAt(index);
                else entries[index] = existing;
            };
            dialog.Controls.AddRange(new Control[] {
                new Label { Text = "ボタン名", AutoSize = true, Location = new Point(16, 14) },
                new Label { Text = "サイトのURL または アプリの場所", AutoSize = true, Location = new Point(16, 79) },
                title, target, browse, save, cancel
            });
            dialog.AcceptButton = save;
            dialog.CancelButton = cancel;
            if (dialog.ShowDialog(this) == DialogResult.OK) RebuildShortcuts();
        }
    }

    private void EditSelected()
    {
        Entry item = Selected();
        if (item != null && item.Kind != "Google") EditEntry(item);
    }

    private void EditEntry(Entry existing)
    {
        string kind = existing == null ? section : existing.Kind;
        bool todo = kind == "TODO";
        bool alarm = kind == "アラーム";
        bool timedAlert = alarm || kind == "リマインダー";
        using (var dialog = new Form { Text = kind + (existing == null ? "を追加" : "を編集"),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, Font = Font,
            ClientSize = new Size(380, 205) })
        {
            var label = new Label { Text = "タイトル", AutoSize = true, Location = new Point(16, 13) };
            var title = new TextBox { MaxLength = 200, Location = new Point(16, 38), Width = 348,
                Text = existing == null ? "" : existing.Title };
            DateTime initial = existing != null && existing.When != DateTime.MinValue ? existing.When : DateTime.Now.AddMinutes(5);
            if (existing == null && kind == "カレンダー" && selectedCalendarDate.HasValue)
                initial = selectedCalendarDate.Value.Add(initial.TimeOfDay);
            var day = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy/MM/dd",
                Location = new Point(16, 77), Width = 166, ShowCheckBox = todo, Value = initial };
            day.Checked = !todo || (existing != null && existing.When != DateTime.MinValue);
            var time = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm",
                ShowUpDown = true, Location = new Point(193, 77), Width = 100, Value = initial, Visible = !todo };
            var daily = new CheckBox { Text = "毎日同じ時刻", AutoSize = true, Location = new Point(16, 111),
                Visible = alarm, Checked = alarm && existing != null && existing.Daily };
            var hint = new Label { Text = todo ? "日付のチェックで期限を設定" : "", AutoSize = true, Location = new Point(16, 112) };
            day.Enabled = !daily.Checked;
            daily.CheckedChanged += delegate { day.Enabled = !daily.Checked; };
            var save = new Button { Text = "保存", Location = new Point(190, 157), Size = new Size(82, 31) };
            var cancel = new Button { Text = "キャンセル", Location = new Point(280, 157), Size = new Size(84, 31), DialogResult = DialogResult.Cancel };
            save.Click += delegate {
                string value = title.Text.Trim();
                if (value.Length == 0)
                {
                    MessageBox.Show(dialog, "タイトルを入力してください。");
                    title.Focus();
                    return;
                }
                DateTime when = todo && !day.Checked ? DateTime.MinValue : day.Value.Date;
                if (!todo) when = when.AddHours(time.Value.Hour).AddMinutes(time.Value.Minute);
                if (daily.Checked)
                {
                    when = DateTime.Today.Add(when.TimeOfDay);
                    if (when <= DateTime.Now) when = when.AddDays(1);
                }
                bool scheduleChanged = existing == null || existing.When != when || existing.Daily != daily.Checked;
                if (timedAlert && scheduleChanged && when <= DateTime.Now)
                {
                    MessageBox.Show(dialog, "現在より後の日時を選んでください。");
                    return;
                }
                var item = new Entry { Kind = kind, Title = value, When = when, Daily = daily.Checked,
                    Done = existing != null && existing.Done,
                    CompletedAtUtc = existing == null ? DateTime.MinValue : existing.CompletedAtUtc,
                    LastAlert = scheduleChanged ? DateTime.MinValue : existing.LastAlert };
                int index = existing == null ? entries.Count : entries.IndexOf(existing);
                if (existing == null) entries.Add(item);
                else entries[index] = item;
                if (Save())
                {
                    dialog.DialogResult = DialogResult.OK;
                }
                else if (existing == null) entries.RemoveAt(index);
                else entries[index] = existing;
            };
            dialog.Controls.AddRange(new Control[] { label, title, day, time, daily, hint, save, cancel });
            dialog.AcceptButton = save;
            dialog.CancelButton = cancel;
            if (dialog.ShowDialog(this) == DialogResult.OK) RefreshList();
        }
    }

    private void EditGoogle()
    {
        using (var dialog = new Form { Text = "Google連携", Font = Font, TopMost = TopMost,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(465, 193),
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false })
        {
            var label = new Label { Text = "iCal 形式の非公開 URL", Bounds = new Rectangle(16, 15, 430, 23) };
            var field = new TextBox { Text = googleUrl, UseSystemPasswordChar = true,
                Bounds = new Rectangle(16, 44, 430, 29) };
            var hint = new Label { Text = "Googleカレンダーの「設定と共有」→「カレンダーの統合」からコピーできます。約15分ごとに更新します。",
                Bounds = new Rectangle(16, 82, 430, 50) };
            var save = new Button { Text = "保存して更新", Bounds = new Rectangle(205, 142, 120, 32) };
            var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel,
                Bounds = new Rectangle(333, 142, 113, 32) };
            var disconnect = new Button { Text = "連携を解除", Enabled = googleUrl.Length != 0,
                Bounds = new Rectangle(16, 142, 105, 32) };
            save.Click += delegate {
                string value = field.Text.Trim();
                if (!GoogleCalendar.IsFeed(value))
                {
                    MessageBox.Show(dialog, "Googleカレンダーの「iCal 形式の非公開 URL」を入力してください。");
                    return;
                }
                if (SetGoogleUrl(value)) dialog.DialogResult = DialogResult.OK;
            };
            disconnect.Click += delegate {
                if (SetGoogleUrl("")) dialog.DialogResult = DialogResult.OK;
            };
            dialog.Controls.AddRange(new Control[] { label, field, hint, save, cancel, disconnect });
            dialog.AcceptButton = save;
            dialog.CancelButton = cancel;
            dialog.ShowDialog(this);
        }
    }

    private bool SetGoogleUrl(string value)
    {
        try { GoogleCalendar.SaveUrl(GoogleFile, value); }
        catch (Exception)
        {
            MessageBox.Show(this, "Google連携の設定を保存できませんでした。");
            return false;
        }
        googleGeneration++;
        googleLoading = false;
        if (googleUrl != value) googleEntries.Clear();
        googleUrl = value;
        googleStatus.Text = "Googleカレンダー未連携";
        if (value.Length != 0) RefreshGoogle();
        else RefreshList();
        return true;
    }

    private void RefreshGoogle()
    {
        if (googleLoading || googleUrl.Length == 0) return;
        googleLoading = true;
        nextGoogleRefresh = DateTime.UtcNow.AddMinutes(15);
        googleStatus.Text = "Googleカレンダーを取得中…";
        UpdateNearClockAgenda();
        googleRefresh.Enabled = false;
        int generation = googleGeneration;
        string url = googleUrl;
        DateTime today = DateTime.Today;
        ThreadPool.QueueUserWorkItem(delegate {
            List<Entry> downloaded = null;
            try { downloaded = GoogleCalendar.Download(url, today.AddYears(-1), today.AddYears(1).AddDays(1)); }
            catch (Exception) { }
            try
            {
                BeginInvoke((Action)delegate {
                    if (generation != googleGeneration || IsDisposed || exiting) return;
                    googleLoading = false;
                    if (downloaded != null)
                    {
                        googleEntries = downloaded;
                        googleStatus.Text = "Googleカレンダー　更新 " + DateTime.Now.ToString("HH:mm") + "　表示範囲は前後1年";
                    }
                    else
                    {
                        googleStatus.Text = "Googleカレンダーを取得できませんでした。接続やURLを確認してください。";
                    }
                    RefreshList();
                });
            }
            catch (InvalidOperationException) { }
        });
    }

    private void CheckAlerts()
    {
        if (alertOpen || alertsPaused || editingAppearance) return;
        DateTime now = DateTime.Now;
        var due = entries.Where(item => item.Kind == "リマインダー" &&
            item.When <= now && (item.Daily ? item.LastAlert.Date < now.Date &&
            now.TimeOfDay >= item.When.TimeOfDay : item.LastAlert == DateTime.MinValue))
            .OrderBy(item => item.When).FirstOrDefault();
        if (due == null) return;
        alertOpen = true;
        try
        {
            DateTime previous = due.LastAlert;
            due.LastAlert = now;
            bool saved = Save();
            if (!saved) due.LastAlert = previous;
            if (!saved)
            {
                alertsPaused = true;
                tray.ShowBalloonTip(5000, Text, "保存エラーのため通知を一時停止しました。保存に成功すると再開します。", ToolTipIcon.Warning);
                return;
            }
            RefreshList();
            using (var sound = new Timer { Interval = 2400 })
            {
                sound.Tick += delegate { SystemSounds.Exclamation.Play(); };
                SystemSounds.Exclamation.Play();

                using (var alert = new Form { Text = due.Kind, TopMost = true, Font = Font,
                    StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(410, 155),
                    FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false })
                {
                    var message = new TextBox { Text = due.Title, Multiline = true, ReadOnly = true,
                        ScrollBars = ScrollBars.Vertical, Bounds = new Rectangle(17, 17, 376, 81) };
                    var close = new Button { Text = "確認", DialogResult = DialogResult.OK,
                        Bounds = new Rectangle(293, 110, 100, 31) };
                    alert.Controls.AddRange(new Control[] { message, close });
                    alert.AcceptButton = close;
                    alert.ActiveControl = close;
                    alert.ShowDialog();
                }
            }
        }
        finally { alertOpen = false; }
    }

    private void LoadEntries()
    {
        try
        {
            if (!File.Exists(file)) return;
            using (var stream = File.OpenRead(file))
                entries = (List<Entry>)new XmlSerializer(typeof(List<Entry>)).Deserialize(stream);
        }
        catch (Exception error)
        {
            MessageBox.Show("保存データを読み込めませんでした。元のデータを保護するため終了します。\n" + error.Message);
            Environment.Exit(1);
        }
    }

    private bool Save()
    {
        if (!WriteXml(file, entries)) return false;
        alertsPaused = false;
        return true;
    }

    private static bool WriteXml<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            using (var stream = File.Create(temp))
                new XmlSerializer(typeof(T)).Serialize(stream, value);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
            return true;
        }
        catch (Exception error)
        {
            MessageBox.Show("保存できませんでした。\n" + error.Message);
            return false;
        }
    }

    private DateTime nextTodoMaintenanceUtc;
    private void ToggleTodo(Entry item)
    {
        if (item == null || item.Kind != "TODO") return;
        bool oldDone = item.Done;
        DateTime oldCompleted = item.CompletedAtUtc;
        item.Done = !item.Done;
        item.CompletedAtUtc = item.Done ? DateTime.UtcNow : DateTime.MinValue;
        if (!Save()) { item.Done = oldDone; item.CompletedAtUtc = oldCompleted; }
        RefreshList();
    }
    private void MaintainCompletedTodos()
    {
        DateTime now = DateTime.UtcNow;
        nextTodoMaintenanceUtc = now.AddMinutes(1);
        var legacy = entries.Where(x => x.Kind == "TODO" && x.Done && x.CompletedAtUtc == DateTime.MinValue).ToList();
        var expired = entries.Where(x => x.Kind == "TODO" && x.Done && x.CompletedAtUtc != DateTime.MinValue && x.CompletedAtUtc <= now.AddDays(-7)).ToList();
        if (legacy.Count == 0 && expired.Count == 0) return;
        var before = entries.ToList();
        foreach (var x in legacy) x.CompletedAtUtc = now;
        entries.RemoveAll(x => expired.Contains(x));
        if (!Save()) {
            entries = before;
            foreach (var x in legacy) x.CompletedAtUtc = DateTime.MinValue;
            nextTodoMaintenanceUtc = now.AddHours(1);
        }
        RefreshList();
    }
    private void DrawTodoRow(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= list.Items.Count) return;
        e.DrawBackground();
        var row = list.Items[e.Index] as Row;
        string value = list.Items[e.Index].ToString();
        Color color = (e.State & DrawItemState.Selected) != 0 ? SystemColors.HighlightText : list.ForeColor;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        if (row != null && row.Entry.Kind == "TODO" && !row.Agenda)
        {
            TextRenderer.DrawText(e.Graphics, row.Entry.Done ? "✓" : "○", e.Font, new Rectangle(e.Bounds.X+5,e.Bounds.Y,24,e.Bounds.Height),color,flags);
            string title = row.Entry.Title ?? "";
            string suffix = row.Entry.When == DateTime.MinValue ? "" : "  ・ " + row.Entry.When.ToString("M/d");
            using (var font = new Font(e.Font, row.Entry.Done ? e.Font.Style | FontStyle.Strikeout : e.Font.Style))
                TextRenderer.DrawText(e.Graphics,title+suffix,font,new Rectangle(e.Bounds.X+32,e.Bounds.Y,Math.Max(0,e.Bounds.Width-32),e.Bounds.Height),color,flags);
        }
        else if (row != null && row.Entry.Kind == "TODO" && row.Entry.Done)
        {
            using (var font = new Font(e.Font,e.Font.Style | FontStyle.Strikeout))
                TextRenderer.DrawText(e.Graphics,value,font,e.Bounds,color,flags);
        }
        else TextRenderer.DrawText(e.Graphics,value,e.Font,e.Bounds,color,flags);
        e.DrawFocusRectangle();
    }

    private readonly ToolTip helpTips = new ToolTip { InitialDelay = 550, ReshowDelay = 150, AutoPopDelay = 12000, ShowAlways = true };
    private static string HelpFor(string id)
    {
        switch (id) {
            case "tab-TODO": return "やること一覧。左の○で完了・戻す。完了項目は7日後に削除されます。";
            case "tab-リマインダー": return "指定日時の通知を登録します。＋追加で新規登録できます。";
            case "tab-アラーム": return "指定時刻に繰り返し音を鳴らすアラームを管理します。";
            case "tab-メモ帳": return "メモを自由に入力できます。入力内容は自動保存されます。";
            case "tab-カレンダー": return "日付と予定一覧を表示します。Google連携から予定を取り込めます。";
            case "agenda-widget": return "今日・明日のGoogleカレンダー予定を表示します。クリックで全件を確認できます。配置モードで移動・拡大できます。";
            case "clock-mode": return "時計だけの表示と通常表示を切り替えます。";
            case "pin": return "他のウィンドウより手前に表示する設定を切り替えます。";
            case "appearance": return "背景画像、色などの外観を変更します。";
            case "hide": return "画面を隠します。通知領域のアイコンから再表示できます。";
            case "add": return "現在の一覧に新しい項目を登録します。";
            case "edit": return "選択中の項目を編集します。";
            case "done": return "選択中のTODOを完了、または未完了に戻します。";
            case "delete": return "選択中の項目を確認して削除します。";
            case "google": return "Googleカレンダーの非公開iCal URLを設定します。";
            case "refresh": return "Googleカレンダーの予定を再取得します。";
            case "agenda": return "過去の予定と今日以降の予定を切り替えます。";
            case "arrange": return "配置モードを切り替えます。ボタンをドラッグして移動し、右下でサイズを変更できます。";
            default: return id != null && id.StartsWith("tab-") ? "この一覧を開きます。ショートカットでは登録したアプリやファイルを起動できます。" : "右クリックメニューから配置や設定を確認できます。";
        }
    }
    private void ShowLauncherHelp(string selectedId = null)
    {
        using (var dialog = new Form { Icon = this.Icon, Text = "WidgeTribe by RITONA 使い方・取扱説明書 (v" + CurrentVersion + ")", Width = 760, Height = 540, StartPosition = FormStartPosition.CenterScreen, TopMost = TopMost, Font = Font })
        {
            var topics = new ListBox { Dock = DockStyle.Left, Width = 205, IntegralHeight = false };
            var detail = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false, BackColor = SystemColors.Window };
            var ids = movableButtons.Select(x => BaseId(x.Value)).Distinct().ToList();
            var names = ids.Select(id => movableButtons.First(x => BaseId(x.Value) == id).Key.Text).ToList();
            var descriptions = ids.Select(id => HelpFor(id)).ToList();
            names.AddRange(new[]{"レイヤー管理","自由配置・サイズ変更","表示・起動設定","レイアウト保存","音声通知設定","バージョン更新","困ったとき"});
            descriptions.AddRange(new[]{
                "レイヤーバーで表示するレイヤーを切り替えます。＋で追加、管理で順序や所属を変更します。ロック中のレイヤーは配置変更できません。",
                "配置を変えるを押し、ボタンをドラッグして移動します。右下のグリップでサイズ変更します。終わったら配置を確定します。右クリックの配置削除は元の登録データとは別です。",
                "右クリックの表示・起動設定から最前面、Windows起動時の自動起動、透明度、フォントを設定できます。",
                "右クリックのレイアウト保存・切替で現在の配置に名前を付けて保存できます。",
                "右クリックの「音声通知設定」で通知を追加できます。時刻・曜日・音量を設定し、標準通知音、Windows読み上げ、WAV／MP3から選んで試聴してください。カレンダー連動では予定名にキーワードを含む日だけ通知します。前日指定時は曜日も前日基準です。",
                "右クリックの最新版を確認 (GitHub) で正式リリースを確認できます。完全自動更新が有効な場合は更新を自動実行します。",
                "ランチャーが見えないときは通知領域のアイコン、または Ctrl + Alt + Space で表示してください。予定が表示されないときはGoogle連携と更新を確認してください。"
            });
            topics.Items.AddRange(names.ToArray());
            topics.SelectedIndexChanged += delegate { int i=topics.SelectedIndex; if(i>=0) detail.Text=names[i]+Environment.NewLine+Environment.NewLine+descriptions[i]; };
            dialog.Controls.Add(detail); dialog.Controls.Add(topics);
            int selected = ids.IndexOf(selectedId);
            topics.SelectedIndex = selected >= 0 ? selected : 0;
            dialog.ShowDialog(this);
        }
    }

    private readonly TextBox memoInput = new TextBox {
        Multiline = true, AcceptsReturn = true, AcceptsTab = true,
        ScrollBars = ScrollBars.Vertical, WordWrap = true,
        BorderStyle = BorderStyle.FixedSingle, ImeMode = ImeMode.On,
        Visible = false, Enabled = true, ReadOnly = false, TabStop = true
    };
    private string MemoFile { get { return Path.Combine(Path.GetDirectoryName(file), "memo.md"); } }
    private void SetupPlainMemo()
    {
        content.Controls.Add(memoInput);
        memoInput.BringToFront();
        try { if (File.Exists(MemoFile)) memoInput.Text = File.ReadAllText(MemoFile); }
        catch (Exception ex) {
            memoInput.ReadOnly = true;
            helpTips.SetToolTip(memoInput, "メモを読み込めませんでした。元データを保護しています: " + ex.Message);
            Shown += delegate { tray.ShowBalloonTip(5000, Text, "メモ読み込み失敗。元データ保護のため編集を停止しました。", ToolTipIcon.Warning); };
        }
        memoInput.TextChanged += delegate {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(MemoFile));
                string temp = MemoFile + ".tmp";
                File.WriteAllText(temp, memoInput.Text, new System.Text.UTF8Encoding(false));
                if (File.Exists(MemoFile)) File.Replace(temp, MemoFile, null); else File.Move(temp, MemoFile);
                helpTips.SetToolTip(memoInput, "自動保存済み");
            } catch (Exception ex) {
                helpTips.SetToolTip(memoInput, "保存失敗: " + ex.Message);
                tray.ShowBalloonTip(5000, Text, "メモ保存失敗: " + ex.Message, ToolTipIcon.Warning);
            }
        };
    }

    private void SetupNearClockAgenda()
    {
        nearClockAgenda = MakeButton("今日・明日の予定", Math.Max(160, ClientSize.Width - 350));
        nearClockAgenda.SetBounds(330, 59, Math.Max(160, ClientSize.Width - 350), 48);
        nearClockAgenda.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        nearClockAgenda.TextAlign = ContentAlignment.MiddleLeft;
        nearClockAgenda.Padding = new Padding(5, 0, 3, 0);
        nearClockAgenda.AutoEllipsis = true;
        nearClockAgenda.Click += delegate { if (!arrangingShortcuts) ShowNearClockAgenda(); };
        Controls.Add(nearClockAgenda);
        RegisterMovableButton(nearClockAgenda, "agenda-widget");
        key.Visible = false;
    }
    private string[] NearClockEvents(DateTime day)
    {
        return googleEntries.Where(x => x.When.Date == day.Date)
            .OrderBy(x => x.AllDay || x.Continues ? 0 : 1).ThenBy(x => x.When)
            .Select(x => (x.AllDay ? "終日" : x.Continues ? "継続" : x.When.ToString("HH:mm")) + " " + (x.Title ?? "").Replace("\r", " ").Replace("\n", " "))
            .ToArray();
    }
    private string NearClockEmptyMessage()
    {
        if (string.IsNullOrEmpty(googleUrl)) return "未連携";
        if (googleLoading) return "取得中…";
        if (googleStatus.Text.Contains("取得できません")) return "取得失敗";
        if (!googleStatus.Text.Contains("更新")) return "未取得";
        return "予定なし";
    }
    private void UpdateNearClockAgenda()
    {
        if (nearClockAgenda == null) return;
        nearClockAgendaDay = DateTime.Today;
        var today = NearClockEvents(nearClockAgendaDay);
        var tomorrow = NearClockEvents(nearClockAgendaDay.AddDays(1));
        string empty = NearClockEmptyMessage();
        string t = today.Length == 0 ? empty : string.Join(" / ", today);
        string n = tomorrow.Length == 0 ? empty : string.Join(" / ", tomorrow);
        string status = googleStatus.Text.Contains("取得できません") && googleEntries.Count > 0 ? "（前回取得分）" : "";
        string text = "今日 " + status + " " + t + Environment.NewLine + "明日 " + status + " " + n;
        if (nearClockAgenda.Text != text) nearClockAgenda.Text = text;
        helpTips.SetToolTip(nearClockAgenda, "今日 " + nearClockAgendaDay.ToString("M/d") + Environment.NewLine + (today.Length == 0 ? empty : string.Join(Environment.NewLine, today)) + Environment.NewLine + "明日 " + nearClockAgendaDay.AddDays(1).ToString("M/d") + Environment.NewLine + (tomorrow.Length == 0 ? empty : string.Join(Environment.NewLine, tomorrow)) + Environment.NewLine + "クリックで全件表示");
    }
    private void ShowNearClockAgenda()
    {
        using (var d = new Form { Text = "今日・明日の予定（Googleカレンダー）", Width = 660, Height = 430, StartPosition = FormStartPosition.CenterParent, TopMost = TopMost, Font = Font })
        {
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Padding = new Padding(10) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i=0;i<2;i++) {
                DateTime day = DateTime.Today.AddDays(i);
                var header = new Label { Text = (i==0 ? "今日 " : "明日 ") + day.ToString("M/d（ddd）", Japanese), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
                var events = NearClockEvents(day);
                var body = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = events.Length == 0 ? NearClockEmptyMessage() : string.Join(Environment.NewLine + Environment.NewLine, events) };
                table.Controls.Add(header, i, 0); table.Controls.Add(body, i, 1);
            }
            var footer = new Label { Text = googleStatus.Text, Dock = DockStyle.Bottom, Height = 30, TextAlign = ContentAlignment.MiddleLeft };
            d.Controls.Add(table); d.Controls.Add(footer);
            d.ShowDialog(this);
        }
    }
}

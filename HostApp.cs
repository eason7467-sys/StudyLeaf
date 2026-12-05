using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace StudyLeaf {
 static class Program {
  [STAThread]
  static int Main(string[] args) {
   if (args.Contains("--self-test")) return Tests.Run(args.Last());
   Application.EnableVisualStyles();
   Application.SetCompatibleTextRenderingDefault(false);
   if (args.Length >= 2 && args[0] == "--qa-capture") {
    return QaCapture.Run(args[1]);
   }
   bool fresh;
   using (new Mutex(true, "StudyLeaf.SingleInstance.V4", out fresh)) {
    if (!fresh) {
     MessageBox.Show("随课已在运行中，可点击桌面悬浮球或右下角托盘图标打开。", "随课", MessageBoxButtons.OK, MessageBoxIcon.Information);
     return 0;
    }
    var store = new Store(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StudyLeaf"));
    Application.Run(new HostWindow(store));
   }
   return 0;
  }
 }

 internal sealed class HostWindow : Form {
  [StructLayout(LayoutKind.Sequential)] struct SnapRect { internal int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
  [DllImport("user32.dll")] static extern bool ReleaseCapture();
  [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp);
  [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);
  [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr handle, int id);

  internal readonly Store store;
  internal Config config;
  internal readonly List<Lesson> all;
  DirectoryOrderData directoryOrder = new DirectoryOrderData();
  internal Lesson lesson;
  internal string chapterView;
  internal bool pendingView;
  internal string activeTab = "notes"; // "notes" | "inbox"
  internal bool inTrash;
  internal string selectedCardId = "", selectedEvidenceId = "", freshImage = "";
  internal string statusMessage = "就绪", statusLevel = "normal";
  internal bool processing, quizBusy;
  internal string retryingId = "";
  internal string LastCaptureNotice { get; private set; }
  internal Func<Lesson, Evidence, bool, Task<string>> ReadEvidenceOverride;

  readonly WebView2 webView;
  bool webReady;
  readonly System.Windows.Forms.Timer auto = new System.Windows.Forms.Timer { Interval = 6500 };
  readonly System.Windows.Forms.Timer recordLimit = new System.Windows.Forms.Timer { Interval = 240000 };
  readonly System.Windows.Forms.Timer systemTheme = new System.Windows.Forms.Timer { Interval = 1200 };
  readonly Recording recording = new Recording();
  Lesson recordLesson;
  string recordChapterId, recordBoundImageId;
  CaptureShortcutBinding captureBinding;
  FloatingBall ball;
  PendingCapture pendingShot;
  ScreenshotCatch dropCatch;
  bool ballTemporary, areaBusy;
  readonly NotifyIcon tray = new NotifyIcon { Text = "随课 4.0 · 学习工作台" };

  int imageCaptureVersion;
  string lastImagePath;
  public int ImageCaptureVersion { get { return imageCaptureVersion; } }
  public bool RecordingNow { get { return recording.Active; } }
  internal WebView2 Browser { get { return webView; } }
  internal bool IsWebReady { get { return webReady; } }
  internal FloatingBall BallWindow { get { return ball; } }

  protected override CreateParams CreateParams {
   get {
    var cp = base.CreateParams;
    cp.Style |= 0x00CF0000; // WS_CAPTION | WS_SYSMENU | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX
    return cp;
   }
  }

  public HostWindow(Store s) {
   store = s;
   config = store.Settings();
   if (String.IsNullOrWhiteSpace(config.ThemeMode)) config.ThemeMode = "dark";
   if (String.IsNullOrWhiteSpace(config.AccentColor) || config.AccentColor == "pine" || config.AccentColor == "clay") {
    // Preserve saved accent; map legacy smoothly inside ModernTheme
   }
   ModernTheme.Apply(config.ThemeMode, config.AccentColor);
   all = store.Lessons();
   foreach (var l in all) ChapterBook.Migrate(l);
   LoadDirectoryOrder();
   lesson = OrderedCourses().FirstOrDefault();
   if (config.LaunchInbox) activeTab = "inbox";

   Text = "随课 4.0 · 学习工作台";
   try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
   AutoScaleMode = AutoScaleMode.Dpi;
   FormBorderStyle = FormBorderStyle.None;
   Size = new Size(1240, 800);
   MinimumSize = new Size(920, 600);
   StartPosition = FormStartPosition.CenterScreen;
   BackColor = ModernTheme.Canvas;
   Padding = new Padding(3);
   AllowDrop = true;
   DragEnter += DragFilter;
   DragDrop += DragImport;

   webView = new WebView2 {
    Dock = DockStyle.Fill,
    DefaultBackgroundColor = ModernTheme.Canvas
   };
   Controls.Add(webView);

   try { tray.Icon = Icon ?? SystemIcons.Application; } catch { tray.Icon = SystemIcons.Application; }
   var trayMenu = new ContextMenuStrip();
   trayMenu.Items.Add("打开随课", null, (a, b) => ShowDesk());
   trayMenu.Items.Add("框选截图", null, async (a, b) => await CaptureArea());
   trayMenu.Items.Add("退出随课", null, (a, b) => Close());
   tray.ContextMenuStrip = trayMenu;
   tray.DoubleClick += (a, b) => ShowDesk();

   auto.Tick += async (a, b) => { auto.Stop(); await OrganizeLesson(lesson, false); };
   recordLimit.Tick += (a, b) => EndRecord();
   systemTheme.Tick += (a, b) => {
    if ((config.ThemeMode ?? "system") == "system") {
     bool wasDark = ModernTheme.IsDark;
     ModernTheme.Apply(config.ThemeMode, config.AccentColor);
     if (wasDark != ModernTheme.IsDark) SyncNativeTheme();
    }
   };

   Shown += async (a, b) => {
    ModernTheme.ApplyWindowFrame(Handle, ModernTheme.IsDark);
    systemTheme.Start();
    ball = new FloatingBall(this);
    tray.Visible = true;
    RegisterHotKey(Handle, 71, 0x4003, 0x56);
    captureBinding = new CaptureShortcutBinding((id, mods, key) => RegisterHotKey(Handle, id, mods, key), id => UnregisterHotKey(Handle, id));
    CaptureShortcutBinding.Change change;
    if (captureBinding.TryStage(CaptureHotkey.FromSaved(config.CaptureShortcut), out change)) { using (change) change.Commit(); }
    else SetStatus("截图快捷键被占用，可在设置中更换", "warn");
    await InitializeWebView();
    Queue();
   };

   FormClosing += (a, b) => {
    systemTheme.Dispose();
    if (pendingShot != null && !pendingShot.IsDisposed) pendingShot.Close();
    HideDropCatch();
    auto.Stop(); auto.Dispose();
    recordLimit.Stop(); recordLimit.Dispose();
    if (recording.Active) EndRecord();
    recording.Dispose();
    UnregisterHotKey(Handle, 71);
    if (captureBinding != null) captureBinding.Dispose();
    tray.Visible = false; tray.Dispose();
    if (ball != null && !ball.IsDisposed) ball.Dispose();
   };
  }

  async Task InitializeWebView() {
   try {
    string userData = Path.Combine(store.Root, "_webview2");
    Directory.CreateDirectory(userData);
    var env = await CoreWebView2Environment.CreateAsync(null, userData);
    await webView.EnsureCoreWebView2Async(env);
    var core = webView.CoreWebView2;
    core.Settings.AreDefaultContextMenusEnabled = false;
    core.Settings.IsStatusBarEnabled = false;
    core.Settings.IsZoomControlEnabled = false;
    core.Settings.AreDevToolsEnabled = true;

    string uiDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui");
    core.SetVirtualHostNameToFolderMapping("app.studyleaf.local", uiDir, CoreWebView2HostResourceAccessKind.Allow);
    core.SetVirtualHostNameToFolderMapping("media.studyleaf.local", store.Root, CoreWebView2HostResourceAccessKind.Allow);
    core.WebMessageReceived += OnWebMessage;
    core.NavigationCompleted += (s, ev) => {
     webReady = true;
     PushState();
    };
    core.Navigate("https://app.studyleaf.local/index.html");
   } catch (Exception ex) {
    MessageBox.Show("无法初始化 WebView2 界面引擎，请确认系统已安装 Microsoft Edge WebView2 Runtime。\n\n" + ex.Message, "随课 4.0", MessageBoxButtons.OK, MessageBoxIcon.Error);
   }
  }

  void SyncNativeTheme() {
   BackColor = ModernTheme.Canvas;
   if (webView != null) webView.DefaultBackgroundColor = ModernTheme.Canvas;
   if (IsHandleCreated) ModernTheme.ApplyWindowFrame(Handle, ModernTheme.IsDark);
   if (ball != null && !ball.IsDisposed) ball.RefreshTheme();
   PushState();
  }

  protected override void OnResize(EventArgs e) {
   base.OnResize(e);
   Padding = WindowState == FormWindowState.Maximized ? Padding.Empty : new Padding(3);
   if (WindowState == FormWindowState.Minimized) Hide();
   if (webReady) PushState();
  }

  protected override void OnVisibleChanged(EventArgs e) {
   base.OnVisibleChanged(e);
   if (ball == null || ball.IsDisposed || IsDisposed || Disposing) return;
   if (Visible) ball.Hide(); else ball.Show();
  }

  public void ShowDesk() { Show(); WindowState = FormWindowState.Normal; Activate(); PushState(); }

  protected override void WndProc(ref Message m) {
   if (m.Msg == 0x312 && m.WParam.ToInt32() == 71) Guard(Clip);
   if (m.Msg == 0x312 && captureBinding != null && captureBinding.Matches(m.WParam.ToInt32())) { var _ = CaptureArea(); }
   if (m.Msg == 0x83 && m.LParam != IntPtr.Zero) {
    if (IsZoomed(m.HWnd)) {
     var rect = (SnapRect)Marshal.PtrToStructure(m.LParam, typeof(SnapRect));
     var work = Screen.FromHandle(m.HWnd).WorkingArea;
     rect.Left = Math.Max(rect.Left, work.Left); rect.Top = Math.Max(rect.Top, work.Top);
     rect.Right = Math.Min(rect.Right, work.Right); rect.Bottom = Math.Min(rect.Bottom, work.Bottom);
     Marshal.StructureToPtr(rect, m.LParam, false);
    }
    m.Result = IntPtr.Zero; return;
   }
   if (m.Msg == 0x84 && WindowState == FormWindowState.Normal) {
    base.WndProc(ref m);
    if (m.Result.ToInt32() == 1) {
     long lp = m.LParam.ToInt64();
     var pt = PointToClient(new Point(unchecked((short)lp), unchecked((short)(lp >> 16))));
     int g = 6;
     bool l = pt.X < g, r = pt.X >= Width - g, t = pt.Y < g, b = pt.Y >= Height - g;
     int h = t ? (l ? 13 : r ? 14 : 12) : b ? (l ? 16 : r ? 17 : 15) : l ? 10 : r ? 11 : 1;
     m.Result = (IntPtr)h;
    }
    return;
   }
   base.WndProc(ref m);
  }

  // ===== Ordering & Helpers =====
  string DirectoryOrderPath { get { return Path.Combine(store.Root, "shelf-order.json"); } }
  void LoadDirectoryOrder() {
   try { directoryOrder = store.Read<DirectoryOrderData>(DirectoryOrderPath) ?? new DirectoryOrderData(); }
   catch { directoryOrder = new DirectoryOrderData(); }
   if (directoryOrder.Courses == null) directoryOrder.Courses = new List<string>();
   if (directoryOrder.Chapters == null) directoryOrder.Chapters = new Dictionary<string, List<string>>();
  }
  void SaveDirectoryOrder() {
   try { store.Write(DirectoryOrderPath, directoryOrder); } catch { }
  }
  static Dictionary<string, int> RankMap(IEnumerable<string> ids) {
   var map = new Dictionary<string, int>(StringComparer.Ordinal);
   if (ids == null) return map;
   int i = 0;
   foreach (var id in ids) {
    if (!String.IsNullOrWhiteSpace(id) && !map.ContainsKey(id)) map[id] = i++;
   }
   return map;
  }
  List<Lesson> OrderedCourses() {
   var ranks = RankMap(directoryOrder.Courses);
   return all.Where(l => !l.DirectoryArchived)
    .OrderByDescending(l => l.DirectoryPinned)
    .ThenBy(l => { int r; return ranks.TryGetValue(l.Id ?? "", out r) ? r : int.MaxValue; })
    .ThenByDescending(l => l.At)
    .ToList();
  }
  List<Chapter> OrderedChapters(Lesson l) {
   if (l == null) return new List<Chapter>();
   List<string> saved = null;
   if (directoryOrder.Chapters != null && l.Id != null) directoryOrder.Chapters.TryGetValue(l.Id, out saved);
   var ranks = RankMap(saved);
   return l.Chapters.Where(c => !c.DirectoryArchived)
    .OrderByDescending(c => c.DirectoryPinned)
    .ThenBy(c => { int r; return ranks.TryGetValue(c.Id ?? "", out r) ? r : int.MaxValue; })
    .ThenBy(c => c.At)
    .ToList();
  }
  internal void ReorderCourse(string fromId, string toId, bool after) {
   if (String.IsNullOrWhiteSpace(fromId) || String.IsNullOrWhiteSpace(toId) || fromId == toId) return;
   var list = OrderedCourses();
   int fromIdx = list.FindIndex(x => x.Id == fromId);
   int toIdx = list.FindIndex(x => x.Id == toId);
   if (fromIdx < 0 || toIdx < 0) return;
   var src = list[fromIdx];
   var dst = list[toIdx];
   bool pinChanged = src.DirectoryPinned != dst.DirectoryPinned;
   if (pinChanged) { src.DirectoryPinned = dst.DirectoryPinned; src.Revision++; store.Save(src); }
   list.RemoveAt(fromIdx);
   toIdx = list.FindIndex(x => x.Id == toId);
   if (toIdx < 0) return;
   list.Insert(toIdx + (after ? 1 : 0), src);
   directoryOrder.Courses = list.Select(x => x.Id).ToList();
   SaveDirectoryOrder();
   PushState();
  }
  internal void ReorderChapter(string courseId, string fromId, string toId, bool after) {
   if (String.IsNullOrWhiteSpace(fromId) || String.IsNullOrWhiteSpace(toId) || fromId == toId) return;
   var l = FindCourse(courseId);
   if (l == null) return;
   var list = OrderedChapters(l);
   int fromIdx = list.FindIndex(x => x.Id == fromId);
   int toIdx = list.FindIndex(x => x.Id == toId);
   if (fromIdx < 0 || toIdx < 0) return;
   var src = list[fromIdx];
   var dst = list[toIdx];
   if (src.DirectoryPinned != dst.DirectoryPinned) { src.DirectoryPinned = dst.DirectoryPinned; l.Revision++; store.Save(l); }
   list.RemoveAt(fromIdx);
   toIdx = list.FindIndex(x => x.Id == toId);
   if (toIdx < 0) return;
   list.Insert(toIdx + (after ? 1 : 0), src);
   if (directoryOrder.Chapters == null) directoryOrder.Chapters = new Dictionary<string, List<string>>();
   directoryOrder.Chapters[l.Id] = list.Select(x => x.Id).ToList();
   SaveDirectoryOrder();
   PushState();
  }
  static bool IsArchivedChapter(Lesson l, string id) { return ChapterBook.IsArchivedChapter(l, id); }
  static string Snip(string s, int n) { return s == null ? "" : (s.Length <= n ? s : s.Substring(0, n) + "…"); }
  Lesson Ensure() {
   if (lesson == null || lesson.DirectoryArchived || !all.Contains(lesson)) {
    lesson = store.New("快速收集 " + DateTime.Now.ToString("MM-dd HH:mm"));
    all.Insert(0, lesson);
    chapterView = null; pendingView = false;
   }
   return lesson;
  }
  internal string ActiveCaptureChapterId(Lesson target) {
   if (target == null || target != lesson) return null;
   return ChapterBook.ResolveCaptureChapter(target, chapterView, pendingView);
  }
  void Guard(Action f) { try { f(); } catch (Exception ex) { SetStatus(ex.Message, "error"); } }
  async void GuardAsync(Func<Task> f) { try { await f(); } catch (Exception ex) { SetStatus(ex.Message, "error"); } }

  internal void SetStatus(string text, string level = "normal") {
   statusMessage = text ?? "";
   statusLevel = level ?? "normal";
   bool warn = level == "warn" || level == "error";
   if (ball != null && !ball.IsDisposed) ball.Signal(statusMessage, warn);
   PushState();
  }
  void Changed(Lesson l) {
   store.Save(l);
   if (l == lesson) { PushState(); Queue(); }
   else PushState();
  }
  bool WorkDue(Lesson l) {
   if (l == null) return false;
   if (l.Evidence.Any(e => StudyRequests.Due(l, e)) || ChapterBook.Pending(l, false).Any()) return true;
   return l.Chapters.Where(ch => !ch.DirectoryArchived).Any(ch => {
    var v = ChapterBook.View(l, ch);
    return v.Evidence.Any(e => StudyRequests.Text(e) == null && !String.IsNullOrWhiteSpace(e.Text)) && ch.LastProcessed != Engine.Fingerprint(v);
   });
  }
  void Queue() { auto.Stop(); if (config.Auto && !String.IsNullOrEmpty(config.Key) && WorkDue(lesson)) auto.Start(); }

  // ===== State Snapshot Push to WebView2 =====
  internal void PushState() {
   if (!webReady || webView == null || webView.IsDisposed || webView.CoreWebView2 == null) return;
   if (InvokeRequired) { BeginInvoke(new Action(PushState)); return; }
   try {
    var cur = lesson;
    var activeCh = cur == null || pendingView ? null : ChapterBook.ActiveChapter(cur, chapterView);
    var state = new {
     version = "4.0.0",
     maximized = WindowState == FormWindowState.Maximized,
     theme = new {
      mode = config.ThemeMode ?? "dark",
      isDark = ModernTheme.IsDark,
      accent = String.IsNullOrWhiteSpace(config.AccentColor) ? "indigo" : config.AccentColor
     },
     sidebarCollapsed = config.SidebarCollapsed,
     activeTab = activeTab,
     inTrash = inTrash,
     recording = RecordingNow,
     processing = processing,
     quizBusy = quizBusy,
     retryingId = retryingId,
     status = new { text = statusMessage, level = statusLevel },
     captureLocation = cur == null ? "自动创建课程" : ChapterBook.CaptureLocation(cur, activeCh == null ? null : activeCh.Id),
     captureAutoChapter = activeCh == null,
     selectedCourseId = cur == null ? null : cur.Id,
     selectedChapterId = activeCh == null ? null : activeCh.Id,
     pendingView = pendingView,
     selectedCardId = selectedCardId,
     selectedEvidenceId = selectedEvidenceId,
     freshImage = freshImage,
     archivedCoursesCount = all.Count(l => l.DirectoryArchived),
     archivedCourses = all.Where(l => l.DirectoryArchived).Select(l => new { id = l.Id, title = l.Title, at = l.At, archivedAt = l.ArchivedAt }).ToArray(),
     courses = OrderedCourses().Select(l => new {
      id = l.Id,
      title = l.Title,
      at = l.At,
      pinned = l.DirectoryPinned,
      pendingCount = l.Evidence.Count(e => !e.InboxDeleted && !e.ReferenceOnly && String.IsNullOrEmpty(e.ChapterId)),
      archivedChapters = l.Chapters.Where(c => c.DirectoryArchived).Select(c => new { id = c.Id, title = c.Title, at = c.At, archivedAt = c.ArchivedAt }).ToArray(),
      chapters = OrderedChapters(l).Select(c => new {
       id = c.Id,
       title = c.Title,
       pinned = c.DirectoryPinned,
       cardCount = l.Cards.Count(k => k.ChapterId == c.Id)
      }).ToArray()
     }).ToArray(),
     currentLesson = cur == null ? null : BuildLessonPayload(cur),
     settings = new {
      themeMode = config.ThemeMode ?? "dark",
      accentColor = String.IsNullOrWhiteSpace(config.AccentColor) ? "indigo" : config.AccentColor,
      captureShortcut = CaptureHotkey.FromSaved(config.CaptureShortcut).Text,
      launchInbox = config.LaunchInbox,
      previewTop = config.PreviewTop,
      autoOrganize = config.Auto,
      apiBase = config.Base ?? "https://api.deepseek.com",
      apiModel = config.Model ?? "deepseek-flash",
      hasKey = !String.IsNullOrEmpty(config.Key),
      speechBase = config.SpeechBase ?? "https://api.deepseek.com/v1",
      speechModel = config.SpeechModel ?? "deepseek-asr",
      hasSpeechKey = !String.IsNullOrEmpty(config.SpeechKey)
     }
    };
    webView.CoreWebView2.PostWebMessageAsJson(Store.J.Serialize(new { type = "state", payload = state }));
   } catch { }
  }

  object BuildLessonPayload(Lesson l) {
   var chapters = OrderedChapters(l);
   var rank = new Dictionary<string, int>();
   for (int i = 0; i < chapters.Count; i++) rank[chapters[i].Id] = i;
   var activeCards = l.Cards
    .Where(c => !IsArchivedChapter(l, c.ChapterId) && (pendingView ? false : (String.IsNullOrEmpty(chapterView) || c.ChapterId == chapterView)))
    .OrderBy(c => { int r; return rank.TryGetValue(c.ChapterId ?? "", out r) ? r : int.MaxValue; })
    .ToList();
   var visibleEvidence = l.Evidence
    .Where(e => !e.ReferenceOnly && (inTrash ? e.InboxDeleted : !e.InboxDeleted && !IsArchivedChapter(l, e.ChapterId)))
    .Where(e => inTrash || (pendingView ? String.IsNullOrEmpty(e.ChapterId) : (String.IsNullOrEmpty(chapterView) || e.ChapterId == chapterView)))
    .Reverse()
    .ToList();

   return new {
    id = l.Id,
    title = l.Title,
    at = l.At,
    revision = l.Revision,
    totalEvidence = l.Evidence.Count(e => !e.InboxDeleted && !e.ReferenceOnly && !IsArchivedChapter(l, e.ChapterId)),
    totalCards = l.Cards.Count(c => !IsArchivedChapter(l, c.ChapterId)),
    cards = activeCards.Select(c => {
     var ch = ChapterBook.Existing(l, c.ChapterId);
     var figs = Store.FiguresFor(l, c).Select(f => {
      var ev = l.Evidence.FirstOrDefault(x => x.Id == f.SourceId);
      return new {
       sourceId = f.SourceId,
       caption = f.Caption ?? "原始配图",
       afterParagraph = f.AfterParagraph,
       url = ev == null || String.IsNullOrEmpty(ev.File) ? null : "https://media.studyleaf.local/" + l.Id + "/" + Uri.EscapeDataString(ev.File)
      };
     }).ToArray();
     return new {
      id = c.Id,
      title = c.Title ?? "",
      body = c.Body ?? "",
      paragraphs = Store.Paragraphs(c.Body).Select(p => Store.DisplayLines(p)).ToArray(),
      chapterId = c.ChapterId,
      chapterTitle = ch == null ? "未分章笔记" : ch.Title,
      open = c.Open,
      quiz = c.Quiz ?? "",
      answer = c.Answer ?? "",
      quizOptions = Engine.CleanOptions(c.QuizOptions, c.CorrectOption),
      correctOption = Engine.CleanOptions(c.QuizOptions, c.CorrectOption) != null ? c.CorrectOption : null,
      sources = c.Sources ?? new string[0],
      figures = figs,
      manuallyEdited = c.ManuallyEdited,
      requestEvidenceId = c.RequestEvidenceId
     };
    }).ToArray(),
    evidence = visibleEvidence.Select(e => {
     var ch = ChapterBook.Existing(l, e.ChapterId);
     bool isImg = Store.Visual(e.File);
     bool isAudio = e.Kind == "录音" && !String.IsNullOrEmpty(e.File);
     var reqCard = StudyRequests.Previous(l, e);
     var boundImg = String.IsNullOrEmpty(e.BoundImageId) ? null : l.Evidence.FirstOrDefault(x => x.Id == e.BoundImageId);
     return new {
      id = e.Id,
      kind = e.Kind ?? "",
      file = e.File ?? "",
      url = String.IsNullOrEmpty(e.File) ? null : "https://media.studyleaf.local/" + l.Id + "/" + Uri.EscapeDataString(e.File),
      isImage = isImg,
      isAudio = isAudio,
      text = e.Text ?? "",
      at = e.At ?? "",
      chapterId = e.ChapterId,
      chapterTitle = ch == null ? "待归类" : ch.Title,
      inboxDeleted = e.InboxDeleted,
      routingPending = e.RoutingPending,
      question = e.Question,
      isDirective = StudyRequests.Text(e) != null,
      boundImageId = e.BoundImageId,
      boundImageUrl = boundImg == null || String.IsNullOrEmpty(boundImg.File) ? null : "https://media.studyleaf.local/" + l.Id + "/" + Uri.EscapeDataString(boundImg.File),
      resultCardId = reqCard == null ? null : reqCard.Id
     };
    }).ToArray(),
    allImages = l.Evidence
     .Where(e => !e.InboxDeleted && !e.ReferenceOnly && Store.Visual(e.File) && File.Exists(store.FileFor(l, e.File)))
     .Where(e => pendingView ? String.IsNullOrEmpty(e.ChapterId) : (String.IsNullOrEmpty(chapterView) || e.ChapterId == chapterView))
     .Select(e => new {
      id = e.Id,
      kind = e.Kind,
      at = e.At,
      chapterId = e.ChapterId,
      url = "https://media.studyleaf.local/" + l.Id + "/" + Uri.EscapeDataString(e.File)
     }).ToArray()
   };
  }

  // ===== WebMessage RPC Dispatcher =====
  async void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e) {
   try {
    var msg = Store.J.Deserialize<Dictionary<string, object>>(e.WebMessageAsJson);
    if (msg == null || !msg.ContainsKey("type")) return;
    string type = Convert.ToString(msg["type"]);

    switch (type) {
     case "ready": PushState(); break;
     case "windowDrag":
      if (WindowState == FormWindowState.Maximized) return;
      ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
      break;
     case "windowMin": WindowState = FormWindowState.Minimized; break;
     case "windowMax":
      if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
      else { MaximizedBounds = Screen.FromHandle(Handle).WorkingArea; WindowState = FormWindowState.Maximized; }
      PushState();
      break;
     case "windowClose": Close(); break;
     case "hideToBall": Hide(); break;
     case "toggleSidebar":
      config.SidebarCollapsed = !config.SidebarCollapsed;
      store.Settings(config); PushState();
      break;
     case "setTab":
      activeTab = Str(msg, "tab") == "inbox" ? "inbox" : "notes";
      inTrash = false; PushState();
      break;
     case "setTrash":
      inTrash = Bool(msg, "value"); PushState();
      break;
     case "selectNav": {
      string cid = Str(msg, "courseId"), chId = Str(msg, "chapterId");
      bool pend = Bool(msg, "pending");
      var found = all.FirstOrDefault(x => x.Id == cid && !x.DirectoryArchived);
      if (found != null) {
       lesson = found;
       chapterView = String.IsNullOrEmpty(chId) ? null : chId;
       pendingView = pend;
       inTrash = false; freshImage = ""; selectedCardId = ""; selectedEvidenceId = "";
       if (pend) activeTab = "inbox";
       else if (!String.IsNullOrEmpty(chapterView)) activeTab = "notes";
       PushState(); Queue();
      }
      break;
     }
     case "selectCard":
      selectedCardId = Str(msg, "cardId") ?? ""; freshImage = ""; PushState();
      break;
     case "selectEvidence":
      selectedEvidenceId = Str(msg, "evidenceId") ?? ""; PushState();
      break;
     case "createCourse": {
      string title = (Str(msg, "title") ?? "").Trim();
      if (title.Length == 0) break;
      lesson = store.New(Snip(title, 80));
      all.Insert(0, lesson); chapterView = null; pendingView = false; inTrash = false; freshImage = "";
      SetStatus("已新建课程「" + lesson.Title + "」", "success");
      break;
     }
     case "renameCourse": {
      var l = FindCourse(Str(msg, "courseId"));
      string title = (Str(msg, "title") ?? "").Trim();
      if (l != null && title.Length > 0) { l.Title = Snip(title, 80); l.Revision++; Changed(l); SetStatus("已重命名为「" + l.Title + "」", "success"); }
      break;
     }
     case "pinCourse": {
      var l = FindCourse(Str(msg, "courseId"));
      if (l != null) { l.DirectoryPinned = !l.DirectoryPinned; l.Revision++; Changed(l); }
      break;
     }
     case "reorderCourse": {
      ReorderCourse(Str(msg, "fromId"), Str(msg, "toId"), Bool(msg, "after"));
      break;
     }
     case "reorderChapter": {
      ReorderChapter(Str(msg, "courseId"), Str(msg, "fromId"), Str(msg, "toId"), Bool(msg, "after"));
      break;
     }
     case "archiveCourse": {
      var l = FindCourse(Str(msg, "courseId"), true);
      bool archived = Bool(msg, "archived");
      if (l == null) break;
      if (archived && RecordingNow) { SetStatus("请先结束录音，再归档课程。", "warn"); break; }
      l.DirectoryArchived = archived; l.ArchivedAt = archived ? Store.Now() : null; l.Revision++;
      store.Save(l);
      if (archived && l == lesson) { lesson = OrderedCourses().FirstOrDefault(); chapterView = null; pendingView = false; }
      else if (!archived && lesson == null) { lesson = l; chapterView = null; pendingView = false; }
      SetStatus(archived ? "课程已归档，原图和笔记均保留" : "课程已恢复到目录", "success");
      break;
     }
     case "deleteArchivedCourse": {
      if (processing || RecordingNow || pendingShot != null) { SetStatus("请先结束录音、整理或待确认截图再删除。", "warn"); break; }
      var l = FindCourse(Str(msg, "courseId"), true);
      if (l != null && l.DirectoryArchived) { store.DeleteArchivedCourse(l); all.Remove(l); SetStatus("已删除归档课程", "success"); }
      break;
     }
     case "createChapter": {
      var l = FindCourse(Str(msg, "courseId")) ?? Ensure();
      string title = (Str(msg, "title") ?? "").Trim();
      if (title.Length == 0) break;
      var ch = ChapterBook.Create(l, title, true);
      if (ch.DirectoryArchived) { SetStatus("同名章节已归档，请先恢复。", "warn"); break; }
      lesson = l; chapterView = ch.Id; pendingView = false; freshImage = "";
      Changed(l); SetStatus("接下来收进「" + l.Title + " / " + ch.Title + "」", "success");
      break;
     }
     case "renameChapter": {
      var l = FindCourse(Str(msg, "courseId"));
      var ch = l == null ? null : ChapterBook.Existing(l, Str(msg, "chapterId"));
      string title = (Str(msg, "title") ?? "").Trim();
      if (l != null && ch != null && title.Length >= 2) { ch.Title = Snip(title, 60); l.Revision++; Changed(l); SetStatus("章节已重命名", "success"); }
      break;
     }
     case "pinChapter": {
      var l = FindCourse(Str(msg, "courseId"));
      var ch = l == null ? null : ChapterBook.Existing(l, Str(msg, "chapterId"));
      if (l != null && ch != null) { ch.DirectoryPinned = !ch.DirectoryPinned; l.Revision++; Changed(l); }
      break;
     }
     case "archiveChapter": {
      if (processing || RecordingNow) { SetStatus("请等整理完成或录音结束后再归档章节。", "warn"); break; }
      var l = FindCourse(Str(msg, "courseId"));
      var ch = l == null ? null : ChapterBook.Existing(l, Str(msg, "chapterId"));
      bool archived = Bool(msg, "archived");
      if (l != null && ch != null) {
       ch.DirectoryArchived = archived; ch.ArchivedAt = archived ? Store.Now() : null;
       if (archived && l.CaptureChapterId == ch.Id) l.CaptureChapterId = null;
       if (archived && l.RecentChapterId == ch.Id) l.RecentChapterId = null;
       l.Revision++; store.Save(l);
       if (archived && l == lesson && chapterView == ch.Id) { chapterView = null; pendingView = false; }
       SetStatus(archived ? "章节已归档，原图和笔记均保留" : "章节已恢复", "success");
      }
      break;
     }
     case "captureArea": await CaptureArea(); break;
     case "pasteClipboard": Guard(Clip); break;
     case "pickFiles": PickFiles(); break;
     case "toggleRecord": ToggleRecord(); break;
     case "addNote": {
      string text = (Str(msg, "text") ?? "").Trim();
      bool isQ = Bool(msg, "isQuestion");
      if (text.Length > 0) CaptureText(text, isQ);
      break;
     }
     case "addStudyRequest": {
      string text = (Str(msg, "text") ?? "").Trim();
      string targetCh = Str(msg, "chapterId");
      if (text.Length == 0) break;
      var l = Ensure();
      var ev = store.Add(l, "整理要求", Snip(text, 1500), null);
      var ch = ChapterBook.ActiveChapter(l, String.IsNullOrEmpty(targetCh) ? ActiveCaptureChapterId(l) : targetCh);
      if (ch != null) ChapterBook.Assign(l, ev, ch.Id, true);
      Changed(l);
      SetStatus(config.Auto ? "已收到整理要求 · 等待生成" : "已保存整理要求 · 点击生成复习笔记即可执行", "success");
      break;
     }
     case "dropFiles": {
      var paths = new List<string>();
      if (e.AdditionalObjects != null) {
       foreach (var obj in e.AdditionalObjects) {
        var f = obj as CoreWebView2File;
        if (f != null && !String.IsNullOrEmpty(f.Path)) paths.Add(f.Path);
       }
      }
      if (paths.Count > 0) Guard(() => Import(paths.ToArray()));
      else SetStatus("未能读取拖入的文件路径，可尝试拖到悬浮球或点添加照片。", "warn");
      break;
     }
     case "dropDataUrl": {
      string dataUrl = Str(msg, "dataUrl") ?? "";
      int comma = dataUrl.IndexOf(',');
      if (comma > 0) {
       var bytes = Convert.FromBase64String(dataUrl.Substring(comma + 1));
       using (var ms = new MemoryStream(bytes))
       using (var img = Image.FromStream(ms)) {
        KeepScreenshot(img);
       }
      }
      break;
     }
     case "moveEvidence": {
      var l = FindCourse(Str(msg, "courseId")) ?? lesson;
      var ev = l == null ? null : l.Evidence.FirstOrDefault(x => x.Id == Str(msg, "evidenceId"));
      string chId = Str(msg, "chapterId");
      if (l != null && ev != null && !String.IsNullOrEmpty(chId)) {
       if (ChapterBook.Assign(l, ev, chId, true)) {
        var ch = ChapterBook.Existing(l, chId);
        Changed(l); SetStatus("素材已移入「" + (ch == null ? "" : ch.Title) + "」", "success");
       }
      }
      break;
     }
     case "editEvidence": {
      var l = FindCourse(Str(msg, "courseId")) ?? lesson;
      var ev = l == null ? null : l.Evidence.FirstOrDefault(x => x.Id == Str(msg, "evidenceId"));
      if (l != null && ev != null) {
       ev.Text = Str(msg, "text") ?? "";
       ev.RoutingPending = false; l.Revision++;
       var ch = ChapterBook.Existing(l, ev.ChapterId);
       if (ch != null) ch.LastProcessed = null;
       Changed(l); SetStatus("素材原文已更新", "success");
      }
      break;
     }
     case "deleteEvidence": {
      var l = FindCourse(Str(msg, "courseId")) ?? lesson;
      var ev = l == null ? null : l.Evidence.FirstOrDefault(x => x.Id == Str(msg, "evidenceId"));
      bool deleted = Bool(msg, "deleted");
      if (l != null && ev != null && ChapterBook.SetInboxDeleted(l, ev, deleted)) {
       l.Revision++; Changed(l);
       SetStatus(deleted ? "已移到已删除（可随时恢复）" : "已恢复素材", "success");
      }
      break;
     }
     case "retryTranscribe": await RetryAudioText(Str(msg, "evidenceId")); break;
     case "reDescribeImage": await ReDescribeImage(Str(msg, "evidenceId")); break;
     case "openExternalFile": {
      var l = FindCourse(Str(msg, "courseId")) ?? lesson;
      var ev = l == null ? null : l.Evidence.FirstOrDefault(x => x.Id == Str(msg, "evidenceId"));
      if (l != null && ev != null && !String.IsNullOrEmpty(ev.File)) {
       string p = store.FileFor(l, ev.File);
       if (File.Exists(p)) Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
      }
      break;
     }
     case "organize": await OrganizeLesson(lesson, true); break;
     case "saveCard": {
      var l = lesson; if (l == null) break;
      string cardId = Str(msg, "id");
      bool create = String.IsNullOrEmpty(cardId);
      Card c = create ? new Card { Id = Store.Id(), Sources = String.IsNullOrEmpty(selectedEvidenceId) ? new string[0] : new[] { selectedEvidenceId } }
                      : l.Cards.FirstOrDefault(x => x.Id == cardId);
      if (c == null) break;
      string title = (Str(msg, "title") ?? "").Trim();
      if (title.Length == 0) { SetStatus("知识点标题不能为空", "warn"); break; }
      c.Title = title; c.Body = Str(msg, "body") ?? ""; c.Quiz = Str(msg, "quiz") ?? ""; c.Answer = Str(msg, "answer") ?? "";
      c.Open = Bool(msg, "open"); c.ManuallyEdited = true;
      if (create) {
       c.ChapterId = ChapterBook.ActiveChapter(l, chapterView) != null ? chapterView : ChapterBook.Create(l, "手写笔记", true).Id;
       l.Cards.Add(c);
      }
      l.Revision++; selectedCardId = c.Id; Changed(l); SetStatus(create ? "已添加新知识点" : "知识点已保存", "success");
      break;
     }
     case "generateQuiz": await GenerateQuiz(Str(msg, "cardId"), Bool(msg, "replace"), Bool(msg, "preferChoice")); break;
     case "exportHtml": ExportHtml(); break;
     case "saveSettings": {
      string mode = Str(msg, "themeMode") ?? config.ThemeMode;
      string accent = Str(msg, "accentColor") ?? config.AccentColor;
      string shortcut = Str(msg, "captureShortcut");
      if (!String.IsNullOrWhiteSpace(shortcut) && captureBinding != null) {
       CaptureShortcutBinding.Change chg;
       var parsed = CaptureHotkey.FromSaved(shortcut);
       if (captureBinding.TryStage(parsed, out chg)) { using (chg) chg.Commit(); config.CaptureShortcut = parsed.Text; }
       else SetStatus("快捷键 " + parsed.Text + " 被占用，保留原快捷键", "warn");
      }
      config.ThemeMode = mode;
      config.AccentColor = accent;
      config.LaunchInbox = Bool(msg, "launchInbox");
      config.PreviewTop = Bool(msg, "previewTop");
      config.Auto = Bool(msg, "autoOrganize");
      store.Settings(config);
      ModernTheme.Apply(config.ThemeMode, config.AccentColor);
      SyncNativeTheme();
      SetStatus("设置已保存", "success");
      Queue();
      break;
     }
     case "saveAiSettings": {
      string baseUrl = (Str(msg, "apiBase") ?? "").Trim();
      string model = (Str(msg, "apiModel") ?? "").Trim();
      string key = Str(msg, "apiKey") ?? "";
      string speechBase = (Str(msg, "speechBase") ?? "").Trim();
      string speechModel = (Str(msg, "speechModel") ?? "").Trim();
      string speechKey = Str(msg, "speechKey") ?? "";
      if (baseUrl.Length > 0) config.Base = baseUrl;
      if (model.Length > 0) config.Model = model;
      if (key.Trim() == "!clear") config.Key = "";
      else if (!String.IsNullOrWhiteSpace(key)) config.Key = Store.Protect(key);
      if (speechBase.Length > 0) config.SpeechBase = speechBase;
      if (speechModel.Length > 0) config.SpeechModel = speechModel;
      if (speechKey.Trim() == "!clear") config.SpeechKey = "";
      else if (!String.IsNullOrWhiteSpace(speechKey)) config.SpeechKey = Store.Protect(speechKey);
      config.Auto = Bool(msg, "autoOrganize");
      store.Settings(config);
      SetStatus("AI 服务设置已加密保存", "success");
      Queue();
      break;
     }
    }
   } catch (Exception ex) {
    SetStatus(ex.Message, "error");
   }
  }

  Lesson FindCourse(string id, bool includeArchived = false) {
   if (String.IsNullOrEmpty(id)) return null;
   return all.FirstOrDefault(x => x.Id == id && (includeArchived || !x.DirectoryArchived));
  }
  static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : null; }
  static bool Bool(Dictionary<string, object> d, string k) { object v; if (!d.TryGetValue(k, out v) || v == null) return false; if (v is bool) return (bool)v; bool b; return Boolean.TryParse(Convert.ToString(v), out b) && b; }

  // ===== Capture & Intake (Exact 3.2.26 Verified Rules) =====
  internal void StageScreenshot(Bitmap image, CapturePixels.MonitorSnapshot monitor = null) {
   if (pendingShot != null && !pendingShot.IsDisposed) { image.Dispose(); pendingShot.Activate(); return; }
   var course = lesson; var pin = course == null ? null : ActiveCaptureChapterId(course);
   pendingShot = new PendingCapture(this, image, course, pin, config.PreviewTop, monitor);
   ballTemporary = ball != null && !ball.Visible;
   if (ballTemporary) ball.Show();
   pendingShot.FormClosed += (a, b) => {
    pendingShot = null; HideDropCatch();
    if (ballTemporary && ball != null && !ball.IsDisposed && Visible) ball.Hide();
    ballTemporary = false;
   };
   pendingShot.Show(); pendingShot.Activate();
   SetStatus("截图待确认 · 收进随课或丢弃");
  }

  public void ShowDropCatch() {
   if (ball == null || ball.IsDisposed) return;
   HideDropCatch();
   var snap = CapturePixels.MonitorAt(new Point(ball.Left + ball.Width / 2, ball.Top + ball.Height / 2));
   int padX = (int)Math.Round(24 * snap.Scale), padY = (int)Math.Round(18 * snap.Scale);
   var target = Rectangle.Intersect(Rectangle.Inflate(ball.Bounds, padX, padY), snap.Work);
   if (target.Width < 20 || target.Height < 20) return;
   dropCatch = new ScreenshotCatch(this, target); dropCatch.Show();
  }
  public void HideDropCatch() { if (dropCatch != null) { dropCatch.Close(); dropCatch.Dispose(); dropCatch = null; } }

  bool dragRevealedBall;
  internal void EnsureBallVisibleForDrag() {
   if (ball != null && !ball.IsDisposed && !ball.Visible) { dragRevealedBall = true; ball.Show(); }
  }
  internal void RestoreBallAfterCancelledDrag() {
   if (dragRevealedBall && ball != null && !ball.IsDisposed && Visible && pendingShot == null) ball.Hide();
   dragRevealedBall = false;
  }

  public void ConfirmPending(string token, Point? dropScreenPoint = null, Rectangle? exactStartRect = null) {
   var p = pendingShot; if (p == null || p.IsDisposed || p.Token != token) return;
   try {
    var targetCourse = p.Course != null && all.Contains(p.Course) && !p.Course.DirectoryArchived ? p.Course : null;
    var targetChapter = targetCourse == p.Course ? p.Assigned : null;
    var dropPt = dropScreenPoint ?? new Point(p.Left + p.Width / 2, p.Top + p.Height / 2);
    Bitmap animCopy = p.Bitmap == null ? null : new Bitmap(p.Bitmap);
    KeepScreenshot(p.Bitmap, targetCourse, targetChapter, true);
    if (ball != null && !ball.IsDisposed && !ball.Visible) ball.Show();
    bool animate = ball != null && !ball.IsDisposed && ball.Visible;
    if (animCopy != null && animate) { ballTemporary = false; dragRevealedBall = false; }
    p.Close();
    if (animCopy != null && animate) {
     ball.PlayBlackHoleIntake(animCopy, dropPt, LastCaptureNotice, exactStartRect);
     if (Visible) {
      var once = new System.Windows.Forms.Timer { Interval = 2200 };
      once.Tick += (a, b) => { once.Stop(); once.Dispose(); if (!IsDisposed && Visible && pendingShot == null && ball != null && !ball.IsDisposed) ball.Hide(); };
      once.Start();
     }
    } else if (animCopy != null) animCopy.Dispose();
   } catch (Exception ex) { SetStatus("截图没有收进来，可以重试。" + ex.Message, "error"); }
  }

  void KeepScreenshot(Image image, Lesson target = null, string assigned = null, bool bound = false) {
   var l = target ?? Ensure(); var pin = bound ? assigned : ActiveCaptureChapterId(l);
   var e = store.Add(l, "课件截图", null, ".png");
   try { image.Save(store.FileFor(l, e.File), ImageFormat.Png); } catch { l.Evidence.Remove(e); throw; }
   Captured(l, e, true, pin);
  }

  public async Task CaptureArea() {
   if (areaBusy || recording.Active || IsDisposed) return;
   if (pendingShot != null && !pendingShot.IsDisposed) { pendingShot.Activate(); return; }
   areaBusy = true; bool restore = ball != null && ball.Visible; if (restore) ball.Hide();
   try {
    await Task.Delay(110); if (IsDisposed) return;
    Bitmap staged = null; CapturePixels.MonitorSnapshot capturedMonitor = null;
    using (var dpi = new CapturePixels.Scope()) {
     capturedMonitor = CapturePixels.MonitorAtCursor();
     var screen = capturedMonitor.Monitor;
     using (var frame = new Bitmap(screen.Width, screen.Height, PixelFormat.Format24bppRgb)) {
      using (var graphics = Graphics.FromImage(frame)) graphics.CopyFromScreen(screen.Location, Point.Empty, screen.Size, CopyPixelOperation.SourceCopy);
      using (var picker = new ScreenshotBox(frame, screen, capturedMonitor.Dpi)) {
       if (picker.ShowDialog() != DialogResult.OK) return;
       staged = ScreenshotBox.Crop(frame, picker.SelectedRegion);
      }
     }
    }
    if (staged != null) StageScreenshot(staged, capturedMonitor);
   } catch (Exception ex) { if (!IsDisposed) SetStatus("截图未保存 · " + ex.Message, "error"); }
   finally { areaBusy = false; if (restore && !IsDisposed && !Visible && ball != null && !ball.IsDisposed) ball.Show(); }
  }

  public void PasteFromBall() { Guard(Clip); }
  public Task ScreenshotFromBall() { return CaptureArea(); }
  public void Clip() {
   if (Clipboard.ContainsImage()) {
    var l = Ensure(); var pin = ActiveCaptureChapterId(l);
    var e = store.Add(l, "课件截图", null, ".png");
    try {
     using (var b = Clipboard.GetImage()) {
      if (b == null) throw new Exception("剪贴板图片无法读取，请再截图一次。");
      b.Save(store.FileFor(l, e.File), ImageFormat.Png);
     }
    } catch { l.Evidence.Remove(e); throw; }
    Captured(l, e, true, pin); return;
   }
   if (Clipboard.ContainsFileDropList()) { Import(Clipboard.GetFileDropList().Cast<string>().ToArray()); return; }
   if (Clipboard.ContainsText()) { CaptureText(Clipboard.GetText(), false); return; }
   SetStatus("剪贴板没有截图、图片文件或文字。", "warn");
  }

  public Bitmap ReadDropPreview() {
   if (String.IsNullOrEmpty(lastImagePath)) return null;
   try {
    using (var f = File.OpenRead(lastImagePath))
    using (var img = Image.FromStream(f)) {
     double factor = Math.Min(1, 96.0 / Math.Max(img.Width, img.Height));
     return new Bitmap(img, Math.Max(1, (int)(img.Width * factor)), Math.Max(1, (int)(img.Height * factor)));
    }
   } catch { return null; }
  }

  public void DragFilter(object o, DragEventArgs e) {
   e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Bitmap) || e.Data.GetDataPresent(DataFormats.UnicodeText) ? DragDropEffects.Copy : DragDropEffects.None;
  }
  public void DragImport(object o, DragEventArgs d) {
   Guard(() => {
    if (d.Data.GetDataPresent(DataFormats.FileDrop)) { Import((string[])d.Data.GetData(DataFormats.FileDrop)); return; }
    if (d.Data.GetDataPresent(DataFormats.Bitmap)) {
     var b = d.Data.GetData(DataFormats.Bitmap) as Image;
     if (b != null) { KeepScreenshot(b); return; }
    }
    var t = d.Data.GetData(DataFormats.UnicodeText) as string;
    if (!String.IsNullOrWhiteSpace(t)) CaptureText(t, false);
   });
  }
  void PickFiles() {
   using (var d = new OpenFileDialog { Multiselect = true, Filter = "照片与截图|*.png;*.jpg;*.jpeg;*.webp;*.bmp|录音|*.wav" }) {
    if (d.ShowDialog(this) == DialogResult.OK) Guard(() => Import(d.FileNames));
   }
  }
  void Import(string[] paths) {
   var valid = (paths ?? new string[0]).Take(25).Where(p => File.Exists(p) && (Store.Visual(p) || Path.GetExtension(p).ToLowerInvariant() == ".wav") && new FileInfo(p).Length <= 20 * 1024 * 1024).ToArray();
   if (valid.Length == 0) { SetStatus("没有可收集的图片或 WAV（每个不超过 20 MB）", "warn"); return; }
   var l = Ensure(); var pin = ActiveCaptureChapterId(l); int n = 0;
   foreach (var p in valid) {
    var ext = Path.GetExtension(p).ToLowerInvariant();
    var e = store.Add(l, ext == ".wav" ? "录音" : "手写照片", null, ext);
    try { File.Copy(p, store.FileFor(l, e.File)); } catch { l.Evidence.Remove(e); throw; }
    Captured(l, e, true, pin, valid.Length > 1); n++;
   }
   if (valid.Length > 1 && n > 0) {
    var notice = "已收下 " + n + " 条 · " + ChapterBook.CaptureLocation(l, pin);
    LastCaptureNotice = notice; SetStatus(notice, "success");
   }
  }
  void CaptureText(string t, bool q) {
   if (String.IsNullOrWhiteSpace(t)) return;
   var l = Ensure(); var pin = ActiveCaptureChapterId(l);
   var e = store.Add(l, q ? "疑问" : "文字", Snip(t.Trim(), 24000), null);
   Captured(l, e, true, pin);
  }

  async void Captured(Lesson l, Evidence e, bool bound = false, string assigned = null, bool suppressNotice = false) {
   var pin = bound ? assigned : ActiveCaptureChapterId(l);
   var targetChapter = ChapterBook.ActiveChapter(l, pin);
   if (targetChapter != null) ChapterBook.Assign(l, e, targetChapter.Id, true);
   try { Changed(l); } catch { l.Evidence.Remove(e); throw; }
   if (Store.Visual(e.File)) {
    lastImagePath = store.FileFor(l, e.File); imageCaptureVersion++;
    if (l == lesson) freshImage = e.Id;
   }
   var notice = "已收下 · " + ChapterBook.CaptureLocation(l, targetChapter == null ? null : targetChapter.Id);
   LastCaptureNotice = notice;
   if (!suppressNotice) SetStatus(notice, "success");
   try {
    string txt = await ReadEvidence(l, e, config.Auto);
    if (!IsDisposed && all.Contains(l) && l.Evidence.Contains(e) && !e.ReferenceOnly && !String.IsNullOrWhiteSpace(txt) && String.IsNullOrWhiteSpace(e.Text)) {
     e.Text = txt; l.Revision++; Changed(l);
     SetStatus(StudyRequests.Text(e) != null ? "识别到整理要求 · 等待生成" : "识别文字已加入 · " + e.Kind, "success");
    }
   } catch { if (!IsDisposed) SetStatus("原件已保存；文字识别未完成，可在收集箱查看。", "warn"); }
  }

  static bool LooksLikeBrokenLocalOcr(string text) {
   if (String.IsNullOrWhiteSpace(text)) return false;
   // Windows local OCR inserts spaces between almost every CJK character ("速 率 方 程") and mangles formulas.
   int cjkSpaced = System.Text.RegularExpressions.Regex.Matches(text, @"[\u4e00-\u9fff]\s+[\u4e00-\u9fff]").Count;
   if (cjkSpaced >= 8) return true;
   return false;
  }

  async Task<string> ReadEvidence(Lesson l, Evidence e, bool allowCloud) {
   if (ReadEvidenceOverride != null) return await ReadEvidenceOverride(l, e, allowCloud);
   if (String.IsNullOrEmpty(e.File)) return "";
   var p = store.FileFor(l, e.File);
   if (Store.Visual(e.File)) {
    // Vision-first when online & API key configured: accurately reads formulas, tables, diagrams & code.
    if (allowCloud && !String.IsNullOrEmpty(config.Key)) {
     try {
      var vision = await Engine.DescribeImage(config, p);
      if (!String.IsNullOrWhiteSpace(vision)) {
       e.OcrFallback = false;
       return vision.Trim();
      }
     } catch {
      // Gracefully fall back to local Windows OCR if offline or using a text-only model.
     }
    }
    var local = await Engine.Ocr(p);
    if (!String.IsNullOrWhiteSpace(local)) e.OcrFallback = true;
    return local;
   }
   if (e.Kind == "录音" && allowCloud && !String.IsNullOrEmpty(config.SpeechKey + (config.SpeechModel == "deepseek-asr" ? config.Key : "")))
    return await Engine.Transcribe(config, p);
   return "";
  }

  async Task ReDescribeImage(string evidenceId) {
   var l = lesson; if (l == null || !String.IsNullOrEmpty(retryingId)) return;
   var e = l.Evidence.FirstOrDefault(x => x.Id == evidenceId && Store.Visual(x.File) && !x.InboxDeleted);
   if (e == null) return;
   if (String.IsNullOrWhiteSpace(config.Key)) { SetStatus("请先在设置中配置支持看图的 AI 密钥。", "warn"); return; }
   retryingId = e.Id; SetStatus("正在用高精度视觉模型重新识别原图…");
   try {
    var txt = await Engine.DescribeImage(config, store.FileFor(l, e.File));
    if (String.IsNullOrWhiteSpace(txt)) { SetStatus("视觉模型未返回内容，原图与旧文字仍保留。", "warn"); return; }
    e.Text = txt.Trim(); e.OcrFallback = false; e.RoutingPending = false; l.Revision++;
    var ch = ChapterBook.Existing(l, e.ChapterId);
    if (ch != null) ch.LastProcessed = null;
    Changed(l);
    SetStatus("高精度看图识别完成，点击「更新复习笔记」即可同步新公式", "success");
   } catch (Exception ex) { SetStatus("视觉识别未完成 · " + ex.Message, "error"); }
   finally { retryingId = ""; PushState(); }
  }

  // ===== Recording (Locked Target & Bound Image on Start) =====
  public void ToggleRecord() { if (RecordingNow) EndRecord(); else StartRecord(); }
  internal void SnapshotRecordTarget() {
   recordLesson = Ensure();
   recordChapterId = ActiveCaptureChapterId(recordLesson);
   var latest = ChapterBook.LatestImage(recordLesson);
   recordBoundImageId = latest == null ? null : latest.Id;
  }
  internal Evidence CommitRecordedAudio(string existingWavPath = null) {
   var l = recordLesson; var chId = recordChapterId; var boundImg = recordBoundImageId;
   recordLesson = null; recordChapterId = null; recordBoundImageId = null;
   if (l == null) throw new InvalidOperationException("当前没有进行中的录音目标。");
   Evidence e = null;
   try {
    e = store.Add(l, "录音", null, ".wav"); e.BoundImageId = boundImg;
    if (existingWavPath != null) File.Copy(existingWavPath, store.FileFor(l, e.File));
    else recording.Stop(store.FileFor(l, e.File));
   } catch { if (recording.Active) recording.Dispose(); if (e != null) l.Evidence.Remove(e); throw; }
   Captured(l, e, true, chId);
   return e;
  }
  void StartRecord() {
   if (RecordingNow) return;
   Guard(() => {
    recording.Start();
    try { SnapshotRecordTarget(); } catch { recordLesson = null; recordChapterId = null; recordBoundImageId = null; recording.Dispose(); throw; }
    recordLimit.Start();
    SetStatus("正在录音 · 再点一下结束，最长 4 分钟");
   });
  }
  public void EndRecord() {
   if (!RecordingNow) return;
   recordLimit.Stop();
   Guard(() => { CommitRecordedAudio(); });
  }

  async Task RetryAudioText(string evidenceId) {
   var l = lesson; if (l == null || !String.IsNullOrEmpty(retryingId)) return;
   var e = l.Evidence.FirstOrDefault(x => x.Id == evidenceId && x.Kind == "录音" && !x.InboxDeleted);
   if (e == null) return;
   retryingId = e.Id; SetStatus("正在转写这段录音…");
   try {
    var txt = await ReadEvidence(l, e, true);
    if (String.IsNullOrWhiteSpace(txt)) { SetStatus("没有识别到人声，原录音仍在，可以播放检查。", "warn"); return; }
    e.Text = txt.Trim(); e.RoutingPending = false; l.Revision++; Changed(l);
    SetStatus(StudyRequests.Text(e) != null ? "识别到整理要求 · 等待生成" : "录音转写已完成", "success");
   } catch (Exception ex) { SetStatus("转写未完成 · " + ex.Message, "error"); }
   finally { retryingId = ""; PushState(); }
  }

  // ===== Organize & Study Requests (Full 3.2.26 Pipeline) =====
  async Task<int> FulfillStudyRequests(Lesson l, List<string> errors) {
   int done = 0;
   foreach (var request in l.Evidence.Where(e => StudyRequests.Due(l, e)).Take(6).ToArray()) {
    var command = StudyRequests.Text(request); if (command == null) continue;
    Evidence boundImage = null;
    if (StudyRequests.IsImageRequest(command)) {
     var resolved = StudyRequests.ResolveBoundImage(l, request, img => !String.IsNullOrEmpty(img.File) && File.Exists(store.FileFor(l, img.File)));
     if (resolved.NeedsRecognition && resolved.Image != null) {
      SetStatus("正在识别绑定的原图…");
      try {
       var recognized = await ReadEvidence(l, resolved.Image, true);
       if (IsDisposed) return done;
       if (!String.IsNullOrWhiteSpace(recognized) && String.IsNullOrWhiteSpace(resolved.Image.Text)) {
        resolved.Image.Text = recognized; l.Revision++; store.Save(l);
       }
      } catch { }
      resolved = StudyRequests.ResolveBoundImage(l, request, img => !String.IsNullOrEmpty(img.File) && File.Exists(store.FileFor(l, img.File)));
     }
     if (!resolved.Ok) { errors.Add(resolved.Error); continue; }
     boundImage = resolved.Image;
    }
    var ch = StudyRequests.Target(l, request, command, boundImage);
    if (ch == null) ch = ChapterBook.Create(l, "整理补充", false);
    SetStatus("正在按要求整理 · " + Snip(command, 36));
    Card result;
    try { result = await Engine.RunStudyRequest(config, l, ch, request, command, boundImage); }
    catch (InvalidDataException ex) { errors.Add(ex.Message); continue; }
    catch (Exception ex) { errors.Add("按要求整理未完成 · " + ex.Message); continue; }
    if (IsDisposed) return done;
    if (request.InboxDeleted || StudyRequests.Text(request) != command) continue;
    var old = StudyRequests.Previous(l, request);
    bool keepOriginal = old != null && (old.ManuallyEdited || old.Locked);
    result.Id = old == null || keepOriginal ? Store.Id() : old.Id;
    result.ChapterId = ch.Id;
    if (old != null && !keepOriginal && old.QuizRequested) {
     result.Quiz = old.Quiz; result.Answer = old.Answer; result.QuizOptions = old.QuizOptions; result.CorrectOption = old.CorrectOption; result.QuizRequested = true;
    }
    if (old == null || keepOriginal) l.Cards.Add(result); else l.Cards[l.Cards.IndexOf(old)] = result;
    if (String.IsNullOrEmpty(request.ChapterId)) ChapterBook.Assign(l, request, ch.Id, false);
    l.Revision++; store.Save(l); done++;
   }
   return done;
  }

  internal async Task OrganizeLesson(Lesson l, bool manual) {
   if (l == null || processing) return;
   if (String.IsNullOrWhiteSpace(config.Key)) { if (manual) SetStatus("请先点击左下角「设置 → AI 服务」填写整理密钥。", "warn"); return; }
   if (l.Evidence.Count == 0) { if (manual) SetStatus("先收一份截图、照片或录音。", "warn"); return; }
   if (!manual && !WorkDue(l)) return;
   processing = true; SetStatus("后台正在整理章节与笔记，您可以继续收素材…");
   bool ok = false;
   try {
    ChapterBook.Migrate(l);
    if (manual) {
     foreach (var missing in l.Evidence.Where(x => !x.InboxDeleted && !x.ReferenceOnly && !IsArchivedChapter(l, x.ChapterId) && !String.IsNullOrWhiteSpace(x.File) && (String.IsNullOrWhiteSpace(x.Text) || (Store.Visual(x.File) && (x.OcrFallback || LooksLikeBrokenLocalOcr(x.Text))))).Take(16).ToArray()) {
      bool upgrading = Store.Visual(missing.File) && !String.IsNullOrWhiteSpace(missing.Text);
      SetStatus(upgrading ? "正在用视觉模型升级识别原图公式…" : "正在识别素材 · " + missing.Kind);
      try {
       var t = upgrading ? await Engine.DescribeImage(config, store.FileFor(l, missing.File)) : await ReadEvidence(l, missing, true);
       if (!String.IsNullOrWhiteSpace(t)) {
        missing.Text = t.Trim(); missing.OcrFallback = false; missing.RoutingPending = false; l.Revision++;
        var mch = ChapterBook.Existing(l, missing.ChapterId); if (mch != null) mch.LastProcessed = null;
        store.Save(l);
       }
      } catch (Exception ex) { if (!upgrading) SetStatus("单条素材识别失败 · " + ex.Message, "warn"); }
     }
    }
    var pending = ChapterBook.Pending(l, manual);
    if (pending.Count > 0) {
     var ids = pending.Select(e => e.Id).ToArray();
     var response = await Engine.SuggestChapters(config, l, pending);
     if (IsDisposed) return;
     ChapterBook.Apply(l, response.Items, ids);
     var recent = pending.LastOrDefault(e => !String.IsNullOrEmpty(e.ChapterId));
     if (recent != null) l.RecentChapterId = recent.ChapterId;
     store.Save(l);
    }
    var errors = new List<string>();
    int updates = 0;
    foreach (var ch in l.Chapters.Where(ch => !ch.DirectoryArchived).ToArray()) {
     var view = ChapterBook.View(l, ch);
     if (!view.Evidence.Any(e => StudyRequests.Text(e) == null && !String.IsNullOrWhiteSpace(e.Text))) continue;
     var digest = Engine.Fingerprint(view); if (ch.LastProcessed == digest) continue;
     var snapshot = Store.J.Deserialize<Lesson>(Store.J.Serialize(view));
     List<Card> changed;
     try { changed = await Engine.Organize(config, snapshot); }
     catch (InvalidDataException ex) { errors.Add(ex.Message); continue; }
     if (IsDisposed) return;
     foreach (var c in changed) {
      int prior = l.Cards.FindIndex(x => x.Id == c.Id);
      if (prior >= 0 && (l.Cards[prior].ProtectedFromAutomation() || l.Cards[prior].ChapterId != ch.Id)) continue;
      var previous = prior < 0 ? null : l.Cards[prior];
      if (!ChapterBook.SafeSources(l, ch, c, previous)) continue;
      ChapterBook.CarryHistoricalFigures(l, ch, c, previous);
      if (previous != null && previous.QuizRequested) { c.Quiz = previous.Quiz; c.Answer = previous.Answer; c.QuizOptions = previous.QuizOptions; c.CorrectOption = previous.CorrectOption; c.QuizRequested = true; }
      c.ChapterId = ch.Id;
      if (prior >= 0) l.Cards[prior] = c; else l.Cards.Add(c);
      updates++;
     }
     ch.LastProcessed = digest; store.Save(l);
    }
    int completedRequests = await FulfillStudyRequests(l, errors);
    if (IsDisposed) return;
    var waiting = l.Evidence.Count(x => !x.InboxDeleted && String.IsNullOrEmpty(x.ChapterId));
    if (errors.Count > 0) {
     var doneSummary = (completedRequests > 0 ? "已按要求整理 " + completedRequests + " 条" : "") + (updates > 0 ? (completedRequests > 0 ? "，" : "") + "已更新 " + updates + " 条笔记" : "");
     SetStatus((doneSummary.Length > 0 ? doneSummary + "，部分未完成 · " : "更新未完成 · ") + errors[0], "warn");
     auto.Stop(); return;
    }
    SetStatus((completedRequests > 0 ? "已按要求整理 " + completedRequests + " 条 · " : "") + (updates > 0 ? "已更新 " + updates + " 条笔记" : completedRequests > 0 ? "请在复习笔记查看" : "暂无需要更新的笔记") + (waiting > 0 ? " · " + waiting + " 条待归类" : ""), updates > 0 || completedRequests > 0 ? "success" : "normal");
    ok = true;
   } catch (Exception ex) {
    if (!IsDisposed) { SetStatus("更新未完成 · " + ex.Message, "error"); auto.Stop(); }
   } finally {
    processing = false;
    if (!IsDisposed) { PushState(); if (ok) Queue(); }
   }
  }

  async Task GenerateQuiz(string cardId, bool replace, bool preferChoice) {
   var l = lesson; if (l == null || quizBusy) return;
   var note = l.Cards.FirstOrDefault(c => c.Id == cardId);
   if (note == null || String.IsNullOrWhiteSpace(note.Body)) { SetStatus("这条笔记没有正文，暂时出不了题。", "warn"); return; }
   if (String.IsNullOrWhiteSpace(config.Key)) { SetStatus("请先在设置中配置 AI 密钥。", "warn"); return; }
   string title = note.Title, body = note.Body, id = note.Id, oldQuiz = note.Quiz;
   quizBusy = true; SetStatus("正在根据这条笔记出题…");
   try {
    var q = await Engine.MakeQuiz(config, title, body, preferChoice);
    if (IsDisposed || !all.Contains(l)) return;
    var current = l.Cards.FirstOrDefault(c => c.Id == id);
    if (current == null || current.Body != body || current.Title != title || current.Quiz != oldQuiz) { SetStatus("笔记已变化，未覆盖您的内容。"); return; }
    if (replace && preferChoice && q.QuizOptions == null && !String.IsNullOrWhiteSpace(oldQuiz)) { SetStatus("这条暂时出不成可靠的单选题，保留了原来的题。", "warn"); return; }
    current.Quiz = q.Question; current.Answer = q.Answer; current.QuizOptions = preferChoice ? q.QuizOptions : null; current.CorrectOption = preferChoice ? q.CorrectOption : null; current.QuizRequested = true;
    store.Save(l);
    SetStatus(q.QuizOptions == null ? "问答题已生成" : "四选一自测题已生成", "success");
   } catch (Exception ex) { if (!IsDisposed) SetStatus("没有生成自测题 · " + ex.Message, "error"); }
   finally { quizBusy = false; if (!IsDisposed) PushState(); }
  }

  void ExportHtml() {
   if (lesson == null) return;
   using (var d = new SaveFileDialog { Filter = "离线复习讲义|*.html", FileName = lesson.Title + " · 随课讲义.html", DefaultExt = "html", AddExtension = true }) {
    if (d.ShowDialog(this) != DialogResult.OK) return;
    var selected = ChapterBook.ActiveChapter(lesson, chapterView);
    Lesson view;
    if (selected != null) view = ChapterBook.View(lesson, selected, true);
    else {
     var notes = lesson.Cards.Where(c => !IsArchivedChapter(lesson, c.ChapterId)).ToList();
     var linked = new HashSet<string>(notes.SelectMany(c => c.Sources ?? new string[0]));
     view = new Lesson { Id = lesson.Id, Title = lesson.Title, At = lesson.At, Cards = notes, Evidence = lesson.Evidence.Where(e => (!e.ReferenceOnly && !IsArchivedChapter(lesson, e.ChapterId)) || linked.Contains(e.Id)).ToList() };
    }
    File.WriteAllText(d.FileName, store.Html(view), new UTF8Encoding(false));
    SetStatus("已导出离线网页讲义", "success");
   }
  }
 }

 public class DirectoryOrderData {
  public List<string> Courses = new List<string>();
  public Dictionary<string, List<string>> Chapters = new Dictionary<string, List<string>>();
 }

 static class Tests {
  public static int Run(string root) {
   try {
    var s = new Store(root);
    var l = s.New("坐标 <测试>");
    var e = s.Add(l, "课件截图", "Actor 原点和组件原点", ".png");
    using (var b = new Bitmap(12, 12)) { b.SetPixel(2, 2, Color.Green); b.Save(s.FileFor(l, e.File), ImageFormat.Png); }
    var q = s.Add(l, "疑问", "Make Vector 是谁的原点？", null);
    s.Save(l); l = s.Lessons().Single();
    var c = Engine.ParseCards("{\"Cards\":[{\"Title\":\"坐标变换\",\"Body\":\"<script>禁止执行</script>\",\"Quiz\":\"改成零？\",\"Answer\":\"取决于 T\",\"Sources\":[\"" + e.Id + "\",\"unknown\"]}]}", l).Single();
    if (c.Sources.Length != 1 || c.Sources[0] != e.Id) throw new Exception("invalid source filter");
    l.Cards.Add(c); c.Locked = true; s.Save(l);
    var html = s.Html(l);
    if (html.Contains("<script>") || !html.Contains("data:image/png;base64,") || !html.Contains("href='#e" + e.Id + "'") || !html.Contains("自测")) throw new Exception("export not self-contained");
    if (s.Lessons().Single().Cards.Count != 1 || s.Lessons().Single().Evidence.Count != 2) throw new Exception("lesson did not persist");
    var config = new Config { Key = Store.Protect("testing-value-only") }; s.Settings(config);
    if (Store.Secret(s.Settings().Key) != "testing-value-only" || File.ReadAllText(Path.Combine(root, "settings.json")).Contains("testing-value-only")) throw new Exception("key protection failed");
    // Also verify 3.2.26 / 4.0 natural dictation single-image binding
    var rec = new Evidence { Kind = "录音", Text = "帮我记录一下我传的截图。", BoundImageId = e.Id };
    if (StudyRequests.Text(rec) == null || !StudyRequests.IsImageRequest(StudyRequests.Text(rec))) throw new Exception("natural single-image dictation failed");
    File.WriteAllText(Path.Combine(root, "self-test-result.txt"), "PASS v4 persistence, evidence linkage, JSON validation, safe HTML, inline images, review question, DPAPI, single-image binding");
    return 0;
   } catch (Exception ex) { File.WriteAllText(Path.Combine(root, "self-test-result.txt"), ex.ToString()); return 1; }
  }
 }

 static class QaCapture {
  static void Pump(int ms) {
   var end = Environment.TickCount + ms;
   while (Environment.TickCount < end) { Application.DoEvents(); Thread.Sleep(15); }
  }
  static void WaitTask(Task task, int timeoutMs = 15000) {
   var end = Environment.TickCount + timeoutMs;
   while (!task.IsCompleted) {
    Application.DoEvents();
    Thread.Sleep(15);
    if (Environment.TickCount > end) throw new TimeoutException("WebView2 capture timed out");
   }
   task.GetAwaiter().GetResult();
  }
  static string WaitTaskStr(Task<string> task, int timeoutMs = 15000) {
   WaitTask(task, timeoutMs);
   return task.Result;
  }
  static void SnapWeb(HostWindow form, string outPath) {
   using (var fs = File.Create(outPath)) {
    WaitTask(form.Browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs));
   }
  }
  public static int Run(string outDir) {
   try {
    if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
    Directory.CreateDirectory(outDir);
    string dataDir = Path.Combine(outDir, "IsolatedData");
    var store = new Store(dataDir);
    store.Settings(new Config { ThemeMode = "dark", AccentColor = "indigo", Auto = true, Key = Store.Protect("qa-mock") });

    var phys = store.New("物理化学");
    var chKin = ChapterBook.Create(phys, "化学动力学与反应速率", true);
    var chSurf = ChapterBook.Create(phys, "固-液界面现象", true);
    var img1 = store.Add(phys, "课件截图", "2. 固体表面吸附 接触角 θ 定义与杨氏方程", ".png");
    img1.ChapterId = chSurf.Id;
    using (var bmp = new Bitmap(680, 380))
    using (var g = Graphics.FromImage(bmp)) {
     g.Clear(Color.FromArgb(24, 30, 44));
     using (var pen = new Pen(Color.FromArgb(99, 130, 255), 3)) {
      g.DrawLine(pen, 80, 290, 600, 290);
      g.DrawArc(pen, 200, 150, 280, 280, 180, 180);
     }
     using (var f = new Font("Microsoft YaHei UI", 18, FontStyle.Bold))
     using (var b = new SolidBrush(Color.White))
      g.DrawString("固-液-气三相接触角 θ 与杨氏方程示意图", f, b, 110, 42);
     bmp.Save(store.FileFor(phys, img1.File), ImageFormat.Png);
    }
    var img2 = store.Add(phys, "课件截图", "二级反应半衰期与初始浓度成反比", ".png");
    img2.ChapterId = chKin.Id;
    using (var bmp = new Bitmap(640, 320))
    using (var g = Graphics.FromImage(bmp)) {
     g.Clear(Color.FromArgb(26, 36, 42));
     using (var f = new Font("Microsoft YaHei UI", 18, FontStyle.Bold))
     using (var b = new SolidBrush(Color.White))
      g.DrawString("二级反应：1/c_A - 1/c_{A,0} = kt", f, b, 110, 130);
     bmp.Save(store.FileFor(phys, img2.File), ImageFormat.Png);
    }
    var rec = store.Add(phys, "录音", "帮我总结这张图", ".wav");
    rec.BoundImageId = img2.Id; rec.ChapterId = chKin.Id;
    File.WriteAllBytes(store.FileFor(phys, rec.File), new byte[44]);

    phys.Cards.Add(new Card {
     Id = Store.Id(), ChapterId = chKin.Id, Title = "零级与二级反应半衰期公式",
     Body = "约定：用 -dc_{A}/dt 表示反应物 A 的消耗速率。\n零级反应（AI 补充）：\n-dc_{A}/dt = k\nt_{1/2} = c_{A,0} / (2k)\n适用条件：反应速率与浓度无关，半衰期与初始浓度成正比。\n二级反应（单一反应物）：\n-dc_{A}/dt = k c_{A}^{2}\n1/c_{A} - 1/c_{A,0} = kt\nt_{1/2} = 1 / (k c_{A,0})\n核心结论：二级反应的半衰期与初始浓度成反比。",
     Quiz = "对于单一反应物 A 的二级反应，其半衰期 t_{1/2} 与初始浓度 c_{A,0} 是什么关系？",
     Answer = "由 t_{1/2} = 1 / (k c_{A,0}) 可知，二级反应半衰期与初始浓度成反比。",
     QuizOptions = new[] { "成反比", "成正比", "与初始浓度无关", "与初始浓度的平方成正比" },
     CorrectOption = 0,
     Sources = new[] { img2.Id, rec.Id },
     Figures = new[] { new Figure { SourceId = img2.Id, Caption = "课件原图 · 二级反应速率与半衰期", AfterParagraph = 6 } }
    });
    phys.Cards.Add(new Card {
     Id = Store.Id(), ChapterId = chSurf.Id, Title = "固-液界面接触角与杨氏方程",
     Body = "平衡时界面张力沿固体表面方向满足杨氏方程：\n\\gamma_{sg} = \\gamma_{sl} + \\gamma_{lg} \\cos\\theta\n\\cos\\theta = (\\gamma_{sg} - \\gamma_{sl}) / \\gamma_{lg}\n符号说明：γ_sg 为固-气界面张力，γ_sl 为固-液界面张力，γ_lg 为液-气界面张力。",
     Sources = new[] { img1.Id },
     Figures = new[] { new Figure { SourceId = img1.Id, Caption = "固-液界面接触角示意图", AfterParagraph = 2 } }
    });
    store.Save(phys);

    var empty = store.New("222 · 随手便签");
    var pendingImg = store.Add(empty, "课件截图", "随手截的一张待整理截图", ".png");
    File.Copy(store.FileFor(phys, img2.File), store.FileFor(empty, pendingImg.File));
    store.Save(empty);

    using (var form = new HostWindow(store) { Size = new Size(1280, 820) }) {
     form.Show();
     int waited = 0;
     while (!form.IsWebReady && waited < 10000) { Pump(50); waited += 50; }
     if (!form.IsWebReady) throw new Exception("WebView2 did not finish loading");
     Pump(500);

     // 1. Dark notes view (物理化学) 100% + fit zoom + inline edit & font bar check
     form.Size = new Size(1600, 920); Pump(150);
     form.lesson = form.all.First(x => x.Title == "物理化学");
     form.chapterView = null; form.activeTab = "notes"; form.PushState(); Pump(400);
     SnapWeb(form, Path.Combine(outDir, "01_dark_notes_100.png"));
     // Verify rail wheel step does NOT push page-header out of view, then test header collapse & reorder
     var hdrBefore = WaitTaskStr(form.Browser.CoreWebView2.ExecuteScriptAsync("Math.round(document.getElementById('page-header').getBoundingClientRect().top)"));
     WaitTask(form.Browser.CoreWebView2.ExecuteScriptAsync("document.getElementById('rail-ticks').dispatchEvent(new WheelEvent('wheel',{deltaY:120,bubbles:true,cancelable:true}));"));
     Pump(350);
     var hdrAfter = WaitTaskStr(form.Browser.CoreWebView2.ExecuteScriptAsync("Math.round(document.getElementById('page-header').getBoundingClientRect().top)"));
     if (hdrBefore != hdrAfter) throw new Exception("page-header shifted on rail scroll: " + hdrBefore + " -> " + hdrAfter);
     form.ReorderChapter(phys.Id, chSurf.Id, chKin.Id, false);
     form.ReorderCourse(phys.Id, empty.Id, false);
     Pump(250);
     WaitTask(form.Browser.CoreWebView2.ExecuteScriptAsync("document.getElementById('btn-header').click();"));
     Pump(300);
     SnapWeb(form, Path.Combine(outDir, "11_header_collapsed_and_reordered.png"));
     WaitTask(form.Browser.CoreWebView2.ExecuteScriptAsync("document.getElementById('btn-header').click();"));
     Pump(250);
     WaitTask(form.Browser.CoreWebView2.ExecuteScriptAsync("for(let i=0;i<9;i++)document.getElementById('font-out').click();document.getElementById('note-rail').classList.add('is-open');"));
     Pump(300);
     SnapWeb(form, Path.Combine(outDir, "10_outline_rail_and_8px_font.png"));
     WaitTask(form.Browser.CoreWebView2.ExecuteScriptAsync("document.getElementById('note-rail').classList.remove('is-open');document.getElementById('font-reset').click();document.getElementById('font-in').click();document.getElementById('font-in').click();document.querySelector('[data-edit-card]').click();"));
     Pump(300);
     SnapWeb(form, Path.Combine(outDir, "06_inline_edit_and_font_bar.png"));
     WaitTask(form.Browser.CoreWebView2.ExecuteScriptAsync("document.getElementById('ie-cancel').click();document.getElementById('font-reset').click();"));
     form.Size = new Size(1280, 820); Pump(150);

     // 2. Dark empty dropzone + fresh preview (222 · 随手便签)
     form.lesson = form.all.First(x => x.Title.StartsWith("222"));
     form.chapterView = null; form.activeTab = "notes"; form.PushState(); Pump(400);
     SnapWeb(form, Path.Combine(outDir, "02_dark_empty_dropzone.png"));

     // 3. Dark inbox view (物理化学)
     form.lesson = form.all.First(x => x.Title == "物理化学");
     form.activeTab = "inbox"; form.PushState(); Pump(400);
     SnapWeb(form, Path.Combine(outDir, "03_dark_inbox.png"));

     // 4. Light Craft paper theme (物理化学 notes)
     form.config.ThemeMode = "light"; ModernTheme.Apply("light", "indigo");
     form.activeTab = "notes"; form.PushState(); Pump(500);
     SnapWeb(form, Path.Combine(outDir, "04_light_craft_notes.png"));

     // 5. Floating ball & redesigned PendingCapture previews (amber dark + light indigo)
     form.config.ThemeMode = "dark"; ModernTheme.Apply("dark", "amber");
     form.BallWindow.RefreshTheme(); form.BallWindow.Show(); Pump(150);
     using (var bshot = new Bitmap(form.BallWindow.Width, form.BallWindow.Height)) {
      form.BallWindow.DrawToBitmap(bshot, form.BallWindow.ClientRectangle);
      bshot.Save(Path.Combine(outDir, "05_ball_dark.png"), ImageFormat.Png);
     }
     form.BallWindow.Hide();
     var pSnap = CapturePixels.MonitorAtCursor();
     using (var pcDark = new PendingCapture(form, new Bitmap(store.FileFor(phys, img2.File)), phys, null, false, pSnap)) {
      pcDark.Show(); Pump(150);
      using (var shot = new Bitmap(pcDark.Width, pcDark.Height)) {
       pcDark.DrawToBitmap(shot, pcDark.ClientRectangle);
       shot.Save(Path.Combine(outDir, "07_pending_capture_dark_amber.png"), ImageFormat.Png);
      }
      pcDark.Close();
     }
     ModernTheme.Apply("light", "indigo");
     using (var pcLight = new PendingCapture(form, new Bitmap(store.FileFor(phys, img1.File)), phys, chSurf.Id, false, pSnap)) {
      pcLight.Show(); Pump(150);
      using (var shot = new Bitmap(pcLight.Width, pcLight.Height)) {
       pcLight.DrawToBitmap(shot, pcLight.ClientRectangle);
       shot.Save(Path.Combine(outDir, "08_pending_capture_light_indigo.png"), ImageFormat.Png);
      }
      pcLight.Close();
     }
     using (var srcImg = new Bitmap(store.FileFor(phys, img2.File))) {
      using (var f1 = BlackHoleVortex.RenderFrameSample(srcImg, Color.FromArgb(229, 149, 86), 0.28f)) f1.Save(Path.Combine(outDir, "09a_vortex_28.png"), ImageFormat.Png);
      using (var f2 = BlackHoleVortex.RenderFrameSample(srcImg, Color.FromArgb(229, 149, 86), 0.50f)) f2.Save(Path.Combine(outDir, "09b_vortex_50.png"), ImageFormat.Png);
      using (var f3 = BlackHoleVortex.RenderFrameSample(srcImg, Color.FromArgb(229, 149, 86), 0.74f)) f3.Save(Path.Combine(outDir, "09c_vortex_74.png"), ImageFormat.Png);
     }
    }
    File.WriteAllText(Path.Combine(outDir, "qa-capture.txt"), "PASS");
    return 0;
   } catch (Exception ex) {
    File.WriteAllText(Path.Combine(outDir, "qa-capture.txt"), ex.ToString());
    return 1;
   }
  }
 }
}

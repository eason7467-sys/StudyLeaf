using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace StudyLeaf {
 internal static class ModernTheme {
  public static bool IsDark { get; private set; }
  public static string AccentId { get; private set; }
  public static Color Canvas { get { return IsDark ? Color.FromArgb(21, 23, 27) : Color.FromArgb(252, 251, 249); } }
  public static Color Sidebar { get { return IsDark ? Color.FromArgb(16, 17, 20) : Color.FromArgb(244, 243, 239); } }
  public static Color Surface { get { return IsDark ? Color.FromArgb(28, 31, 38) : Color.FromArgb(255, 255, 255); } }
  public static Color Elevated { get { return IsDark ? Color.FromArgb(35, 39, 49) : Color.FromArgb(247, 246, 242); } }
  public static Color Border { get { return IsDark ? Color.FromArgb(48, 53, 66) : Color.FromArgb(228, 226, 219); } }
  public static Color Ink { get { return IsDark ? Color.FromArgb(238, 241, 247) : Color.FromArgb(26, 28, 34); } }
  public static Color Muted { get { return IsDark ? Color.FromArgb(148, 156, 173) : Color.FromArgb(107, 111, 124); } }
  public static Color Danger { get { return IsDark ? Color.FromArgb(240, 101, 108) : Color.FromArgb(214, 62, 70); } }
  public static Color Accent {
   get {
    switch ((AccentId ?? "indigo").ToLowerInvariant()) {
     case "sage": case "pine": return IsDark ? Color.FromArgb(72, 196, 142) : Color.FromArgb(42, 138, 98);
     case "amber": case "clay": return IsDark ? Color.FromArgb(229, 149, 86) : Color.FromArgb(189, 102, 42);
     case "rose": return IsDark ? Color.FromArgb(224, 118, 150) : Color.FromArgb(186, 68, 106);
     default: return IsDark ? Color.FromArgb(106, 136, 255) : Color.FromArgb(59, 91, 219);
    }
   }
  }
  public static Color OnAccent {
   get {
    if (!IsDark) return Color.White;
    switch ((AccentId ?? "indigo").ToLowerInvariant()) {
     case "sage": case "pine": return Color.FromArgb(11, 25, 19);
     case "amber": case "clay": return Color.FromArgb(29, 18, 8);
     case "rose": return Color.FromArgb(29, 12, 18);
     default: return Color.White;
    }
   }
  }

  public static bool SystemPrefersDark() {
   try {
    using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) {
     var val = key == null ? null : key.GetValue("AppsUseLightTheme");
     if (val is int) return (int)val == 0;
    }
   } catch { }
   return true;
  }

  public static void Apply(string themeMode, string accent) {
   var m = (themeMode ?? "dark").ToLowerInvariant();
   IsDark = m == "dark" || (m == "system" && SystemPrefersDark());
   AccentId = String.IsNullOrWhiteSpace(accent) ? "indigo" : accent.Trim().ToLowerInvariant();
  }

  public static GraphicsPath RoundRect(Rectangle r, int radius) {
   var p = new GraphicsPath();
   int d = Math.Max(2, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
   p.AddArc(r.X, r.Y, d, d, 180, 90);
   p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
   p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
   p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
   p.CloseFigure();
   return p;
  }

  public static Font UiFont(float pt, bool bold = false) {
   return new Font("Microsoft YaHei UI", pt, bold ? FontStyle.Bold : FontStyle.Regular);
  }

  [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
  public static void ApplyWindowFrame(IntPtr hwnd, bool dark) {
   if (hwnd == IntPtr.Zero) return;
   try {
    int round = 2; // DWMWCP_ROUND
    DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
    int darkVal = dark ? 1 : 0;
    DwmSetWindowAttribute(hwnd, 20, ref darkVal, sizeof(int));
   } catch { }
  }
 }

 internal static class CapturePixels {
  [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
  [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
  [StructLayout(LayoutKind.Sequential)] internal struct MinMaxInfo { public Point Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
  public sealed class MonitorSnapshot {
   public Rectangle Monitor, Work;
   public uint Dpi;
   public float Scale { get { return Math.Max(1f, Dpi / 96f); } }
  }
  [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
  [DllImport("user32.dll")] static extern bool GetCursorPos(out Point pos);
  [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, uint flags);
  [DllImport("user32.dll", CharSet = CharSet.Auto)] static extern bool GetMonitorInfo(IntPtr m, ref MonitorInfo value);
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] static extern uint GetDpiForSystem();
  [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
  [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

  public sealed class Scope : IDisposable {
   readonly IntPtr old;
   public Scope() {
    try {
     old = SetThreadDpiAwarenessContext(new IntPtr(-4));
     if (old == IntPtr.Zero) old = SetThreadDpiAwarenessContext(new IntPtr(-3));
    } catch (EntryPointNotFoundException) { }
   }
   public void Dispose() { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
  }

  public static uint DpiForMonitor(IntPtr monitor) {
   if (monitor != IntPtr.Zero) {
    try { uint dx, dy; if (GetDpiForMonitor(monitor, 0, out dx, out dy) == 0 && dx >= 96 && dx <= 480) return dx; }
    catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
   }
   try { uint sys = GetDpiForSystem(); if (sys >= 96 && sys <= 480) return sys; } catch (EntryPointNotFoundException) { }
   return 96;
  }

  public static uint DpiForControl(Control c) {
   if (c != null && !c.IsDisposed && c.IsHandleCreated) {
    try { uint d = GetDpiForWindow(c.Handle); if (d >= 96 && d <= 480) return d; } catch (EntryPointNotFoundException) { }
   }
   return MonitorAtCursor().Dpi;
  }

  public static MonitorSnapshot MonitorAt(Point p) {
   var m = MonitorFromPoint(p, 2);
   var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
   if (m != IntPtr.Zero && GetMonitorInfo(m, ref info)) {
    return new MonitorSnapshot {
     Monitor = Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom),
     Work = Rectangle.FromLTRB(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom),
     Dpi = DpiForMonitor(m)
    };
   }
   var fallback = Screen.FromPoint(p);
   return new MonitorSnapshot { Monitor = fallback.Bounds, Work = fallback.WorkingArea, Dpi = DpiForMonitor(IntPtr.Zero) };
  }

  public static MonitorSnapshot MonitorAtCursor() {
   Point p; if (!GetCursorPos(out p)) p = Cursor.Position;
   return MonitorAt(p);
  }

  public static void FitWindow(IntPtr handle, Rectangle r) {
   SetWindowPos(handle, new IntPtr(-1), r.X, r.Y, r.Width, r.Height, 0x0040 | 0x0200);
  }

  public static Rectangle ToFrame(Rectangle client, Size viewport, Size frame) {
   if (viewport.Width < 1 || viewport.Height < 1) return Rectangle.Empty;
   var clipped = Rectangle.Intersect(client, new Rectangle(Point.Empty, viewport));
   if (clipped.IsEmpty) return Rectangle.Empty;
   double x = (double)frame.Width / viewport.Width, y = (double)frame.Height / viewport.Height;
   return Rectangle.Intersect(
    Rectangle.FromLTRB((int)Math.Floor(clipped.Left * x), (int)Math.Floor(clipped.Top * y), (int)Math.Ceiling(clipped.Right * x), (int)Math.Ceiling(clipped.Bottom * y)),
    new Rectangle(Point.Empty, frame)
   );
  }
 }

 internal sealed class ModernButton : Button {
  public bool Primary;
  bool hover, down;
  public ModernButton(string text, EventHandler click, bool primary = false) {
   Text = text; Primary = primary;
   FlatStyle = FlatStyle.Flat;
   FlatAppearance.BorderSize = 0;
   Cursor = Cursors.Hand;
   AutoSize = true;
   Font = ModernTheme.UiFont(9.5f, primary);
   Padding = new Padding(14, 6, 14, 6);
   MinimumSize = new Size(76, 34);
   Margin = new Padding(0, 0, 8, 0);
   UseMnemonic = false;
   SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
   Click += click;
  }
  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; down = false; Invalidate(); }
  protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } }
  protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
  protected override void OnPaint(PaintEventArgs e) {
   var g = e.Graphics;
   g.SmoothingMode = SmoothingMode.AntiAlias;
   g.PixelOffsetMode = PixelOffsetMode.HighQuality;
   g.Clear(Parent == null ? ModernTheme.Surface : Parent.BackColor);
   var rect = new Rectangle(1, 1, Width - 3, Height - 3);
   Color bg = Primary ? ModernTheme.Accent : (hover ? ModernTheme.Elevated : ModernTheme.Surface);
   if (Primary && hover) bg = ControlPaint.Light(bg, 0.08f);
   if (down) bg = ControlPaint.Dark(bg, 0.06f);
   using (var path = ModernTheme.RoundRect(rect, 8)) {
    using (var brush = new SolidBrush(bg)) g.FillPath(brush, path);
    if (!Primary) {
     using (var pen = new Pen(ModernTheme.Border, 1f)) g.DrawPath(pen, path);
    }
   }
   TextRenderer.DrawText(g, Text, Font, ClientRectangle, Primary ? ModernTheme.OnAccent : ModernTheme.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
  }
 }

 internal sealed class PendingCapture : Form {
  public const string DragKey = "StudyLeaf.PendingCapture";
  public readonly Bitmap Bitmap;
  public readonly string Token = Store.Id();
  public Lesson Course { get; private set; }
  public string Assigned { get; private set; }

  readonly HostWindow host;
  readonly float scale;
  readonly Stopwatch age = Stopwatch.StartNew();
  readonly ContextMenuStrip targetMenu = new ContextMenuStrip { ShowImageMargin = false };

  Rectangle headerRect, targetPillRect, frameRect, overlayBarRect, confirmRect, trashRect;
  bool hoverTarget, hoverImage, hoverTrash, hoverConfirm;
  bool draggingWindow, dragCandidate;
  Point dragOrigin, dragCursorStart, imgDownAt;

  public static Size AdaptiveSize(Rectangle work, float scale) {
   float k = Math.Max(1f, Math.Min(3f, scale));
   int w = (int)Math.Round(416 * k), h = (int)Math.Round(302 * k);
   int maxW = Math.Max(350, (int)Math.Round(work.Width * 0.65)), maxH = Math.Max(250, (int)Math.Round(work.Height * 0.65));
   return new Size(Math.Min(maxW, Math.Max(372, w)), Math.Min(maxH, Math.Max(268, h)));
  }

  public static Point Place(Rectangle screen, Size window, bool top, float scale = 1f) {
   float k = Math.Max(1f, Math.Min(3f, scale));
   int rightPad = (int)Math.Round(28 * k), topPad = (int)Math.Round(26 * k), bottomPad = (int)Math.Round(152 * k), minTop = (int)Math.Round(14 * k);
   return new Point(Math.Max(screen.Left, screen.Right - window.Width - rightPad), Math.Max(screen.Top + minTop, top ? screen.Top + topPad : screen.Bottom - window.Height - bottomPad));
  }

  public PendingCapture(HostWindow h, Bitmap bitmap, Lesson course, string pinned, bool previewTop = false, CapturePixels.MonitorSnapshot monitor = null) {
   host = h; Bitmap = bitmap; Course = course; Assigned = pinned;
   var snap = monitor ?? CapturePixels.MonitorAtCursor();
   scale = Math.Max(1f, Math.Min(3f, snap.Scale));

   Text = "随课 · 截图待确认";
   FormBorderStyle = FormBorderStyle.None;
   StartPosition = FormStartPosition.Manual;
   ShowInTaskbar = false; TopMost = true; KeyPreview = true;
   AutoScaleMode = AutoScaleMode.None;
   Size = AdaptiveSize(snap.Work, scale);
   Location = Place(snap.Work, Size, previewTop, scale);
   BackColor = ModernTheme.Surface;
   ForeColor = ModernTheme.Ink;
   SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

   targetMenu.Font = ModernTheme.UiFont(9.2f);
   targetMenu.Renderer = new TargetMenuRenderer();
   ComputeLayout();
  }

  int S(float px) { return Math.Max(1, (int)Math.Round(px * scale)); }
  Font PxFont(float px, bool bold = false) { return new Font("Microsoft YaHei UI", Math.Max(10f, px * scale), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }

  void ComputeLayout() {
   int pad = S(10);
   int headH = S(30);
   headerRect = new Rectangle(pad, S(8), Width - pad * 2, headH);

   string loc = ChapterBook.CaptureLocation(Course, Assigned);
   using (var f = PxFont(12f, true)) {
    var sz = TextRenderer.MeasureText(loc, f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    int pillW = Math.Min(Math.Max(S(104), sz.Width + S(52)), Math.Max(S(140), headerRect.Width - S(82)));
    int pillH = S(26);
    targetPillRect = new Rectangle(headerRect.Left, headerRect.Top + (headH - pillH) / 2, pillW, pillH);
   }

   int frameTop = headerRect.Bottom + S(6);
   frameRect = new Rectangle(pad, frameTop, Width - pad * 2, Math.Max(S(140), Height - frameTop - pad));

   // Floating glass pill overlaid on bottom-center of the image: [收进随课] + [垃圾桶]
   int btnH = S(32), confirmW = S(98), trashSz = S(32), gap = S(6), barPad = S(5);
   int barW = confirmW + trashSz + gap + barPad * 2;
   int barH = btnH + barPad * 2;
   overlayBarRect = new Rectangle(frameRect.Left + (frameRect.Width - barW) / 2, frameRect.Bottom - barH - S(10), barW, barH);
   confirmRect = new Rectangle(overlayBarRect.Left + barPad, overlayBarRect.Top + barPad, confirmW, btnH);
   trashRect = new Rectangle(confirmRect.Right + gap, overlayBarRect.Top + barPad, trashSz, btnH);
  }

  void OpenTargetMenu() {
   targetMenu.Items.Clear();
   var courses = host.all.FindAll(l => !l.DirectoryArchived);
   if (courses.Count == 0) return;
   foreach (var c in courses) {
    var coursePick = c;
    var parentItem = new ToolStripMenuItem(coursePick.Title + "（自动归章）");
    parentItem.Checked = Course == coursePick && String.IsNullOrEmpty(Assigned);
    parentItem.Click += (a, b) => { Course = coursePick; Assigned = null; ComputeLayout(); Invalidate(); };
    targetMenu.Items.Add(parentItem);
    foreach (var ch in coursePick.Chapters) {
     if (ch.DirectoryArchived) continue;
     var chPick = ch;
     var chItem = new ToolStripMenuItem("   └  " + chPick.Title);
     chItem.Checked = Course == coursePick && Assigned == chPick.Id;
     chItem.Click += (a, b) => { Course = coursePick; Assigned = chPick.Id; ComputeLayout(); Invalidate(); };
     targetMenu.Items.Add(chItem);
    }
   }
   targetMenu.Show(PointToScreen(new Point(targetPillRect.Left, targetPillRect.Bottom + S(4))));
  }

  protected override void OnHandleCreated(EventArgs e) {
   base.OnHandleCreated(e);
   ModernTheme.ApplyWindowFrame(Handle, ModernTheme.IsDark);
  }
  protected override void OnResize(EventArgs e) { base.OnResize(e); ComputeLayout(); }

  protected override void OnMouseMove(MouseEventArgs e) {
   base.OnMouseMove(e);
   if (draggingWindow) {
    var pt = Cursor.Position;
    Location = new Point(dragOrigin.X + pt.X - dragCursorStart.X, dragOrigin.Y + pt.Y - dragCursorStart.Y);
    return;
   }
   if (imgDragging) {
    UpdateImageDrag(Cursor.Position);
    return;
   }
   if (dragCandidate && e.Button == MouseButtons.Left && Math.Abs(e.X - imgDownAt.X) + Math.Abs(e.Y - imgDownAt.Y) >= S(6)) {
    dragCandidate = false;
    StartImageDrag(Cursor.Position);
    return;
   }
   bool ht = targetPillRect.Contains(e.Location);
   bool hf = confirmRect.Contains(e.Location);
   bool hd = trashRect.Contains(e.Location);
   bool hi = frameRect.Contains(e.Location) && !overlayBarRect.Contains(e.Location);
   if (ht != hoverTarget || hi != hoverImage || hd != hoverTrash || hf != hoverConfirm) {
    hoverTarget = ht; hoverImage = hi; hoverTrash = hd; hoverConfirm = hf;
    Cursor = (ht || hd || hf) ? Cursors.Hand : (hi || headerRect.Contains(e.Location)) ? Cursors.SizeAll : Cursors.Default;
    Invalidate();
   }
  }

  bool imgDragging;
  DragCardOverlay dragGhost;
  bool dragOverBall;

  void StartImageDrag(Point cursor) {
   imgDragging = true;
   Capture = true;
   Opacity = 0.28;
   host.EnsureBallVisibleForDrag();
   dragGhost = new DragCardOverlay(Bitmap, scale);
   dragGhost.Show();
   UpdateImageDrag(cursor);
  }

  void UpdateImageDrag(Point cursor) {
   if (dragGhost == null || dragGhost.IsDisposed) return;
   var ball = host.BallWindow;
   bool near = false;
   float pull = 0f;
   Point ballCenter = cursor;
   if (ball != null && !ball.IsDisposed && ball.Visible) {
    var catchZone = Rectangle.Inflate(ball.Bounds, S(56), S(48));
    ballCenter = new Point(ball.Left + ball.Width / 2, ball.Top + ball.Height / 2);
    double dist = Math.Sqrt(Math.Pow(cursor.X - ballCenter.X, 2) + Math.Pow(cursor.Y - ballCenter.Y, 2));
    near = catchZone.Contains(cursor) || dist <= S(92);
    pull = (float)Math.Max(0.0, Math.Min(1.0, 1.0 - dist / S(190)));
   }
   if (near != dragOverBall) {
    dragOverBall = near;
    if (ball != null && !ball.IsDisposed) ball.SetGravityHover(near);
   }
   dragGhost.MoveWithGravity(cursor, ballCenter, pull, near);
  }

  void EndImageDrag(Point cursor, bool commit) {
   imgDragging = false;
   Capture = false;
   bool shouldConfirm = commit && dragOverBall;
   dragOverBall = false;
   var ball = host.BallWindow;
   if (ball != null && !ball.IsDisposed) ball.SetGravityHover(false);
   if (dragGhost != null) { dragGhost.Close(); dragGhost.Dispose(); dragGhost = null; }
   if (shouldConfirm) {
    host.ConfirmPending(Token, cursor);
   } else if (!IsDisposed) {
    Opacity = 1.0;
    host.RestoreBallAfterCancelledDrag();
   }
  }

  protected override void OnMouseLeave(EventArgs e) {
   base.OnMouseLeave(e);
   if (imgDragging) return;
   hoverTarget = hoverImage = hoverTrash = hoverConfirm = false;
   Cursor = Cursors.Default;
   Invalidate();
  }

  protected override void OnMouseDown(MouseEventArgs e) {
   base.OnMouseDown(e);
   if (e.Button != MouseButtons.Left) return;
   if (confirmRect.Contains(e.Location)) {
    var drawR = Bitmap == null ? frameRect : FitImageRect(frameRect, Bitmap.Size, S(6));
    var screenDraw = new Rectangle(PointToScreen(drawR.Location), drawR.Size);
    host.ConfirmPending(Token, new Point(screenDraw.Left + screenDraw.Width / 2, screenDraw.Top + screenDraw.Height / 2), screenDraw);
    return;
   }
   if (trashRect.Contains(e.Location)) { Close(); return; }
   if (targetPillRect.Contains(e.Location)) { OpenTargetMenu(); return; }
   if (frameRect.Contains(e.Location) && !overlayBarRect.Contains(e.Location)) { dragCandidate = true; imgDownAt = e.Location; Capture = true; return; }
   if (headerRect.Contains(e.Location)) { draggingWindow = true; dragOrigin = Location; dragCursorStart = Cursor.Position; Capture = true; }
  }

  protected override void OnMouseUp(MouseEventArgs e) {
   base.OnMouseUp(e);
   if (imgDragging) { EndImageDrag(Cursor.Position, e.Button == MouseButtons.Left); return; }
   draggingWindow = false; dragCandidate = false; Capture = false;
  }

  protected override void OnMouseCaptureChanged(EventArgs e) {
   base.OnMouseCaptureChanged(e);
   if (imgDragging) EndImageDrag(Cursor.Position, false);
  }

  static Rectangle FitImageRect(Rectangle container, Size imgSize, int pad) {
   int cw = Math.Max(1, container.Width - pad * 2), ch = Math.Max(1, container.Height - pad * 2);
   double ratio = Math.Min((double)cw / Math.Max(1, imgSize.Width), (double)ch / Math.Max(1, imgSize.Height));
   int w = Math.Max(1, (int)Math.Round(imgSize.Width * ratio));
   int h = Math.Max(1, (int)Math.Round(imgSize.Height * ratio));
   return new Rectangle(container.X + (container.Width - w) / 2, container.Y + (container.Height - h) / 2, w, h);
  }

  protected override void OnPaint(PaintEventArgs e) {
   var g = e.Graphics;
   g.SmoothingMode = SmoothingMode.AntiAlias;
   g.PixelOffsetMode = PixelOffsetMode.HighQuality;
   g.Clear(ModernTheme.Surface);

   // Subtle top ambient highlight bar
   using (var accentGlow = new LinearGradientBrush(new Rectangle(0, 0, Width, S(54)), Color.FromArgb(ModernTheme.IsDark ? 22 : 14, ModernTheme.Accent), Color.FromArgb(0, ModernTheme.Accent), LinearGradientMode.Vertical))
    g.FillRectangle(accentGlow, 0, 0, Width, S(54));

   // 1. Header: Target Course/Chapter Selector Pill
   Color pillBg = hoverTarget ? ModernTheme.Elevated : Color.FromArgb(ModernTheme.IsDark ? 20 : 12, ModernTheme.Ink);
   using (var pillPath = ModernTheme.RoundRect(targetPillRect, S(8))) {
    using (var b = new SolidBrush(pillBg)) g.FillPath(b, pillPath);
    using (var p = new Pen(hoverTarget ? ModernTheme.Accent : ModernTheme.Border, 1f)) g.DrawPath(p, pillPath);
   }
   int dotSz = S(7);
   using (var dotBrush = new SolidBrush(ModernTheme.Accent))
    g.FillEllipse(dotBrush, targetPillRect.Left + S(10), targetPillRect.Top + (targetPillRect.Height - dotSz) / 2, dotSz, dotSz);
   string locText = ChapterBook.CaptureLocation(Course, Assigned);
   using (var tf = PxFont(12f, true)) {
    var tr = new Rectangle(targetPillRect.Left + S(21), targetPillRect.Top, Math.Max(20, targetPillRect.Width - S(38)), targetPillRect.Height);
    TextRenderer.DrawText(g, locText, tf, tr, ModernTheme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
   }
   // Down chevron inside target pill
   int cx = targetPillRect.Right - S(13), cy = targetPillRect.Top + targetPillRect.Height / 2;
   using (var cp = new Pen(ModernTheme.Muted, Math.Max(1.3f, 1.3f * scale))) {
    cp.StartCap = LineCap.Round; cp.EndCap = LineCap.Round;
    g.DrawLines(cp, new[] { new Point(cx - S(3.5f), cy - S(1.5f)), new Point(cx, cy + S(2)), new Point(cx + S(3.5f), cy - S(1.5f)) });
   }

   // Resolution badge on right side of header (no X button!)
   if (Bitmap != null) {
    string dims = Bitmap.Width + " × " + Bitmap.Height;
    using (var df = PxFont(11f, false)) {
     var dimRect = new Rectangle(targetPillRect.Right + S(6), headerRect.Top, Math.Max(10, headerRect.Right - targetPillRect.Right - S(8)), headerRect.Height);
     if (dimRect.Width > S(52))
      TextRenderer.DrawText(g, dims, df, dimRect, ModernTheme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPrefix);
    }
   }

   // 2. Central Rounded Image Stage (HighQualityBicubic)
   int frameR = S(11);
   using (var stagePath = ModernTheme.RoundRect(frameRect, frameR)) {
    using (var bg = new SolidBrush(ModernTheme.Canvas)) g.FillPath(bg, stagePath);
    if (Bitmap != null) {
     var drawRect = FitImageRect(frameRect, Bitmap.Size, S(6));
     var savedClip = g.Clip;
     using (var imgClip = ModernTheme.RoundRect(drawRect, S(7))) {
      g.SetClip(imgClip, CombineMode.Intersect);
      g.InterpolationMode = InterpolationMode.HighQualityBicubic;
      g.DrawImage(Bitmap, drawRect);
      g.Clip = savedClip;
     }
    }
    using (var fp = new Pen(hoverImage ? ModernTheme.Accent : ModernTheme.Border, 1f)) g.DrawPath(fp, stagePath);
   }

   // Subtle top-center drag hint when hovering the image
   if (hoverImage) {
    int hintW = S(130), hintH = S(22);
    var hr = new Rectangle(frameRect.Left + (frameRect.Width - hintW) / 2, frameRect.Top + S(8), hintW, hintH);
    using (var hp = ModernTheme.RoundRect(hr, S(11)))
    using (var hb = new SolidBrush(Color.FromArgb(196, 15, 17, 23))) g.FillPath(hb, hp);
    using (var hf = PxFont(10.5f, false))
     TextRenderer.DrawText(g, "按住图片拖向悬浮球", hf, hr, Color.FromArgb(235, 240, 248), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
   }

   // 3. Floating Glass Action Dock overlaid directly on the image: [收进随课] + [Trash Icon]
   using (var dockPath = ModernTheme.RoundRect(overlayBarRect, S(12))) {
    using (var dockBg = new SolidBrush(Color.FromArgb(ModernTheme.IsDark ? 216 : 230, ModernTheme.Surface))) g.FillPath(dockBg, dockPath);
    using (var dockPen = new Pen(Color.FromArgb(ModernTheme.IsDark ? 72 : 46, ModernTheme.Ink), 1f)) g.DrawPath(dockPen, dockPath);
   }

   // Primary Confirm button inside image overlay dock
   Color cBg = hoverConfirm ? ControlPaint.Light(ModernTheme.Accent, 0.08f) : ModernTheme.Accent;
   using (var cp = ModernTheme.RoundRect(confirmRect, S(8)))
   using (var cb = new SolidBrush(cBg)) g.FillPath(cb, cp);
   using (var cf = PxFont(12f, true))
    TextRenderer.DrawText(g, "收进随课", cf, confirmRect, ModernTheme.OnAccent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

   // Trash icon button inside image overlay dock (replaces X / Discard)
   using (var tp = ModernTheme.RoundRect(trashRect, S(8))) {
    if (hoverTrash) {
     using (var tb = new SolidBrush(Color.FromArgb(46, ModernTheme.Danger))) g.FillPath(tb, tp);
     using (var tpen = new Pen(Color.FromArgb(120, ModernTheme.Danger), 1f)) g.DrawPath(tpen, tp);
    } else {
     using (var tb = new SolidBrush(Color.FromArgb(ModernTheme.IsDark ? 22 : 14, ModernTheme.Ink))) g.FillPath(tb, tp);
    }
   }
   DrawTrashIcon(g, trashRect, hoverTrash ? ModernTheme.Danger : ModernTheme.Muted);

   // Crisp outer border
   using (var pen = new Pen(ModernTheme.Border, 1f))
    g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
  }

  void DrawTrashIcon(Graphics g, Rectangle r, Color color) {
   float cx = r.Left + r.Width * 0.5f, cy = r.Top + r.Height * 0.5f;
   float u = scale;
   using (var p = new Pen(color, Math.Max(1.45f, 1.45f * u))) {
    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
    // Lid + handle
    g.DrawLine(p, cx - 6f * u, cy - 4.5f * u, cx + 6f * u, cy - 4.5f * u);
    g.DrawArc(p, cx - 2.4f * u, cy - 7.3f * u, 4.8f * u, 3.2f * u, 180, 180);
    // Bin body
    g.DrawLines(p, new[] {
     new PointF(cx - 4.6f * u, cy - 4.2f * u),
     new PointF(cx - 3.9f * u, cy + 5.8f * u),
     new PointF(cx + 3.9f * u, cy + 5.8f * u),
     new PointF(cx + 4.6f * u, cy - 4.2f * u)
    });
    // Vertical ribs
    g.DrawLine(p, cx - 1.6f * u, cy - 1.5f * u, cx - 1.4f * u, cy + 3.4f * u);
    g.DrawLine(p, cx + 1.6f * u, cy - 1.5f * u, cx + 1.4f * u, cy + 3.4f * u);
   }
  }

  protected override bool ProcessCmdKey(ref Message m, Keys key) {
   if (key == Keys.Escape || key == Keys.Delete) { Close(); return true; }
   if (key == Keys.Enter) {
    if (age.ElapsedMilliseconds > 240) {
     var drawR = Bitmap == null ? frameRect : FitImageRect(frameRect, Bitmap.Size, S(6));
     var screenDraw = new Rectangle(PointToScreen(drawR.Location), drawR.Size);
     host.ConfirmPending(Token, new Point(screenDraw.Left + screenDraw.Width / 2, screenDraw.Top + screenDraw.Height / 2), screenDraw);
    }
    return true;
   }
   return base.ProcessCmdKey(ref m, key);
  }
  protected override void Dispose(bool disposing) {
   if (disposing) {
    if (dragGhost != null && !dragGhost.IsDisposed) { dragGhost.Close(); dragGhost.Dispose(); dragGhost = null; }
    targetMenu.Dispose();
    if (Bitmap != null) Bitmap.Dispose();
   }
   base.Dispose(disposing);
  }

  sealed class TargetMenuRenderer : ToolStripProfessionalRenderer {
   protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
    using (var b = new SolidBrush(ModernTheme.Surface)) e.Graphics.FillRectangle(b, e.AffectedBounds);
   }
   protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
    using (var p = new Pen(ModernTheme.Border)) e.Graphics.DrawRectangle(p, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
   }
   protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
    var r = new Rectangle(4, 2, e.Item.Width - 8, e.Item.Height - 4);
    using (var b = new SolidBrush(e.Item.Selected ? ModernTheme.Elevated : ModernTheme.Surface))
    using (var path = ModernTheme.RoundRect(r, 6)) e.Graphics.FillPath(b, path);
   }
   protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
    var mi = e.Item as ToolStripMenuItem;
    e.TextColor = mi != null && mi.Checked ? ModernTheme.Accent : ModernTheme.Ink;
    base.OnRenderItemText(e);
   }
  }
 }

 internal sealed class ScreenshotCatch : Form {
  protected override bool ShowWithoutActivation { get { return true; } }
  public ScreenshotCatch(HostWindow host, Rectangle bounds) {
   FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Bounds = bounds;
   ShowInTaskbar = false; TopMost = true; AllowDrop = true; BackColor = ModernTheme.Accent; Opacity = .92;
   var label = new Label { Dock = DockStyle.Fill, Text = "松手收进随课", TextAlign = ContentAlignment.MiddleCenter, ForeColor = ModernTheme.OnAccent, Font = ModernTheme.UiFont(10, true), AllowDrop = true };
   Controls.Add(label);
   foreach (Control c in new Control[] { this, label }) {
    c.DragEnter += (a, b) => { b.Effect = b.Data.GetDataPresent(PendingCapture.DragKey, false) ? DragDropEffects.Copy : DragDropEffects.None; };
    c.DragOver += (a, b) => { b.Effect = b.Data.GetDataPresent(PendingCapture.DragKey, false) ? DragDropEffects.Copy : DragDropEffects.None; };
    c.DragDrop += (a, b) => { var token = b.Data.GetData(PendingCapture.DragKey, false) as string; if (token != null) { b.Effect = DragDropEffects.Copy; host.BeginInvoke(new Action(() => host.ConfirmPending(token))); } };
   }
  }
  protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ModernTheme.ApplyWindowFrame(Handle, true); }
 }

 internal sealed class ScreenshotBox : Form {
  readonly Bitmap frame; readonly Rectangle physicalBounds; readonly float dpiScale;
  Point at, now; bool dragging; Rectangle crop;
  public Rectangle SelectedRegion { get { return crop; } }
  public float DpiScale { get { return dpiScale; } }

  public ScreenshotBox(Bitmap source, Rectangle screen, uint monitorDpi = 96) {
   frame = source; physicalBounds = screen; dpiScale = Math.Max(1f, Math.Min(4f, monitorDpi / 96f));
   FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
   Bounds = screen; KeyPreview = true; Cursor = Cursors.Cross; AutoScaleMode = AutoScaleMode.None;
   SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
  }
  protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); CapturePixels.FitWindow(Handle, physicalBounds); }
  protected override void OnLoad(EventArgs e) { base.OnLoad(e); CapturePixels.FitWindow(Handle, physicalBounds); }
  protected override void OnShown(EventArgs e) { base.OnShown(e); CapturePixels.FitWindow(Handle, physicalBounds); Activate(); Invalidate(); }
  protected override void WndProc(ref Message m) {
   if (m.Msg == 0x0024 && m.LParam != IntPtr.Zero) {
    var mmi = (CapturePixels.MinMaxInfo)Marshal.PtrToStructure(m.LParam, typeof(CapturePixels.MinMaxInfo));
    mmi.MaxTrackSize = new Point(Math.Max(mmi.MaxTrackSize.X, physicalBounds.Width + 64), Math.Max(mmi.MaxTrackSize.Y, physicalBounds.Height + 64));
    mmi.MaxSize = mmi.MaxTrackSize;
    Marshal.StructureToPtr(mmi, m.LParam, false);
    m.Result = IntPtr.Zero; return;
   }
   if (m.Msg == 0x02E0) {
    m.Result = IntPtr.Zero;
    if (IsHandleCreated) CapturePixels.FitWindow(Handle, physicalBounds);
    return;
   }
   base.WndProc(ref m);
  }
  public static Rectangle Selection(Point start, Point finish, Size size) {
   var rect = Rectangle.FromLTRB(Math.Min(start.X, finish.X), Math.Min(start.Y, finish.Y), Math.Max(start.X, finish.X), Math.Max(start.Y, finish.Y));
   return Rectangle.Intersect(rect, new Rectangle(Point.Empty, size));
  }
  public static Bitmap Crop(Bitmap image, Rectangle selection) {
   var r = Rectangle.Intersect(selection, new Rectangle(Point.Empty, image.Size));
   if (r.Width < 5 || r.Height < 5) return null;
   return image.Clone(r, PixelFormat.Format32bppArgb);
  }
  internal static Rectangle HudBannerRect(Size viewport, float scale, out Font font, out string text) {
   float k = Math.Max(1f, Math.Min(4f, scale));
   text = "拖动框选区域  ·  Enter 预览全屏  ·  Esc / 右键取消";
   font = new Font("Microsoft YaHei UI", Math.Max(12f, 13.5f * k), FontStyle.Bold, GraphicsUnit.Pixel);
   var measured = TextRenderer.MeasureText(text, font, new Size(Math.Max(200, viewport.Width - (int)Math.Round(48 * k)), 0), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
   int margin = (int)Math.Round(20 * k), padX = (int)Math.Round(18 * k), padY = (int)Math.Round(10 * k);
   int w = Math.Min(Math.Max(140, viewport.Width - margin * 2), measured.Width + padX * 2);
   int h = Math.Max((int)Math.Round(38 * k), measured.Height + padY * 2);
   return new Rectangle(margin, margin, w, h);
  }
  protected override bool ProcessCmdKey(ref Message m, Keys key) {
   if (key == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
   if (key == Keys.Enter) { crop = new Rectangle(Point.Empty, frame.Size); DialogResult = DialogResult.OK; Close(); return true; }
   return base.ProcessCmdKey(ref m, key);
  }
  protected override void OnMouseDown(MouseEventArgs e) {
   base.OnMouseDown(e);
   if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; Close(); return; }
   if (e.Button != MouseButtons.Left) return;
   at = now = e.Location; dragging = true; Capture = true; Invalidate();
  }
  protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (dragging) { now = e.Location; Invalidate(); } }
  protected override void OnMouseUp(MouseEventArgs e) {
   base.OnMouseUp(e); if (!dragging || e.Button != MouseButtons.Left) return;
   dragging = false; Capture = false;
   var r = CapturePixels.ToFrame(Selection(at, e.Location, ClientSize), ClientSize, frame.Size);
   if (r.Width < 5 || r.Height < 5) { Invalidate(); return; }
   crop = r; DialogResult = DialogResult.OK; Close();
  }
  protected override void OnPaint(PaintEventArgs e) {
   var g = e.Graphics;
   g.SmoothingMode = SmoothingMode.AntiAlias;
   g.DrawImage(frame, ClientRectangle, new Rectangle(Point.Empty, frame.Size), GraphicsUnit.Pixel);
   using (var shade = new SolidBrush(Color.FromArgb(115, 13, 16, 24))) g.FillRectangle(shade, ClientRectangle);
   if (dragging) {
    var r = Selection(at, now, ClientSize);
    if (r.Width > 0 && r.Height > 0) {
     var frameRect = CapturePixels.ToFrame(r, ClientSize, frame.Size);
     g.DrawImage(frame, r, frameRect, GraphicsUnit.Pixel);
     float border = Math.Max(2f, 2f * dpiScale);
     using (var p = new Pen(Color.FromArgb(128, 166, 255), border)) g.DrawRectangle(p, r);
     string badge = frameRect.Width + " × " + frameRect.Height;
     using (var bf = new Font("Microsoft YaHei UI", Math.Max(11f, 12f * dpiScale), FontStyle.Bold, GraphicsUnit.Pixel)) {
      var bs = TextRenderer.MeasureText(badge, bf, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
      int bPadX = (int)Math.Round(9 * dpiScale), bPadY = (int)Math.Round(4 * dpiScale);
      int bw = bs.Width + bPadX * 2, bh = bs.Height + bPadY * 2;
      int bx = Math.Max(4, Math.Min(ClientSize.Width - bw - 4, r.Left));
      int by = r.Top - bh - (int)Math.Round(6 * dpiScale) >= 4 ? r.Top - bh - (int)Math.Round(6 * dpiScale) : Math.Min(ClientSize.Height - bh - 4, r.Bottom + (int)Math.Round(6 * dpiScale));
      using (var path = ModernTheme.RoundRect(new Rectangle(bx, by, bw, bh), (int)Math.Round(6 * dpiScale)))
      using (var bbg = new SolidBrush(Color.FromArgb(232, 20, 23, 31))) g.FillPath(bbg, path);
      TextRenderer.DrawText(g, badge, bf, new Rectangle(bx, by, bw, bh), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
     }
    }
   }
   Font hudFont; string hudText;
   var banner = HudBannerRect(ClientSize, dpiScale, out hudFont, out hudText);
   using (hudFont)
   using (var path = ModernTheme.RoundRect(banner, (int)Math.Round(10 * dpiScale)))
   using (var bg = new SolidBrush(Color.FromArgb(232, 20, 23, 31)))
   using (var pen = new Pen(Color.FromArgb(70, 255, 255, 255), Math.Max(1f, dpiScale))) {
    g.FillPath(bg, path); g.DrawPath(pen, path);
    int padX = (int)Math.Round(14 * dpiScale);
    TextRenderer.DrawText(g, hudText, hudFont, new Rectangle(banner.X + padX, banner.Y, Math.Max(20, banner.Width - padX * 2), banner.Height), Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
   }
  }
 }

 internal abstract class LayeredOverlay : Form {
  [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] struct Sz { public int W, H; }
  [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, Alpha, Format; }
  [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref Pt pptDst, ref Sz psize, IntPtr hdcSrc, ref Pt pptSrc, int crKey, ref Blend pblend, int dwFlags);
  [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
  [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
  [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
  [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
  [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
  [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);

  protected override bool ShowWithoutActivation { get { return true; } }
  protected override CreateParams CreateParams {
   get {
    var cp = base.CreateParams;
    cp.ExStyle |= 0x00080000 | 0x00000020 | 0x00000080 | 0x08000000; // LAYERED | TRANSPARENT | TOOLWINDOW | NOACTIVATE
    return cp;
   }
  }
  protected LayeredOverlay() {
   FormBorderStyle = FormBorderStyle.None;
   ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
  }
  protected void Present(Bitmap bmp, Point screenLocation) {
   if (IsDisposed || !IsHandleCreated) return;
   IntPtr screenDc = GetDC(IntPtr.Zero);
   IntPtr memDc = CreateCompatibleDC(screenDc);
   IntPtr hBmp = IntPtr.Zero, oldBmp = IntPtr.Zero;
   try {
    hBmp = bmp.GetHbitmap(Color.FromArgb(0));
    oldBmp = SelectObject(memDc, hBmp);
    var size = new Sz { W = bmp.Width, H = bmp.Height };
    var src = new Pt { X = 0, Y = 0 };
    var dst = new Pt { X = screenLocation.X, Y = screenLocation.Y };
    var blend = new Blend { Op = 0, Flags = 0, Alpha = 255, Format = 1 };
    UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
   } finally {
    if (oldBmp != IntPtr.Zero) SelectObject(memDc, oldBmp);
    if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
    DeleteDC(memDc);
    ReleaseDC(IntPtr.Zero, screenDc);
   }
  }
 }

 internal sealed class DragCardOverlay : LayeredOverlay {
  readonly Bitmap thumb;
  readonly float uiScale;
  readonly int canvasW, canvasH;
  public DragCardOverlay(Bitmap source, float scale) {
   uiScale = Math.Max(1f, Math.Min(3f, scale));
   int maxDim = (int)Math.Round(154 * uiScale);
   double k = Math.Min(1.0, (double)maxDim / Math.Max(1, Math.Max(source.Width, source.Height)));
   int tw = Math.Max(32, (int)Math.Round(source.Width * k));
   int th = Math.Max(24, (int)Math.Round(source.Height * k));
   thumb = new Bitmap(tw, th, PixelFormat.Format32bppPArgb);
   using (var g = Graphics.FromImage(thumb)) {
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.DrawImage(source, 0, 0, tw, th);
   }
   canvasW = tw + (int)Math.Round(60 * uiScale);
   canvasH = th + (int)Math.Round(60 * uiScale);
   Size = new Size(canvasW, canvasH);
  }
  public void MoveWithGravity(Point cursor, Point ballCenter, float pull, bool captured) {
   if (!IsHandleCreated) CreateHandle();
   // Subtle gravitational drift toward the floating ball as you get close
   float drift = pull * pull * (captured ? 0.24f : 0.12f);
   int cx = (int)Math.Round(cursor.X + (ballCenter.X - cursor.X) * drift);
   int cy = (int)Math.Round(cursor.Y + (ballCenter.Y - cursor.Y) * drift);
   float cardScale = 1f - pull * (captured ? 0.22f : 0.08f);
   float tiltDeg = Math.Max(-14f, Math.Min(14f, (ballCenter.X - cursor.X) * 0.06f * pull));

   using (var frame = new Bitmap(canvasW, canvasH, PixelFormat.Format32bppPArgb))
   using (var g = Graphics.FromImage(frame)) {
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    g.Clear(Color.Transparent);

    g.TranslateTransform(canvasW * 0.5f, canvasH * 0.5f);
    g.RotateTransform(tiltDeg);
    g.ScaleTransform(cardScale, cardScale);

    int pad = (int)Math.Round(5 * uiScale);
    int cw = thumb.Width + pad * 2, ch = thumb.Height + pad * 2;
    var cardRect = new Rectangle(-cw / 2, -ch / 2, cw, ch);
    int r = (int)Math.Round(10 * uiScale);

    // Soft floating shadow
    for (int i = 3; i >= 1; i--) {
     var sr = new Rectangle(cardRect.X - i * 2, cardRect.Y + i * 2, cardRect.Width + i * 4, cardRect.Height + i * 4);
     using (var sp = ModernTheme.RoundRect(sr, r + i))
     using (var sb = new SolidBrush(Color.FromArgb(24, 0, 0, 0))) g.FillPath(sb, sp);
    }
    using (var cp = ModernTheme.RoundRect(cardRect, r)) {
     using (var bg = new SolidBrush(Color.FromArgb(242, ModernTheme.Surface))) g.FillPath(bg, cp);
     var imgRect = new Rectangle(cardRect.X + pad, cardRect.Y + pad, thumb.Width, thumb.Height);
     var prevClip = g.Clip;
     using (var ic = ModernTheme.RoundRect(imgRect, Math.Max(4, r - 3))) {
      g.SetClip(ic, CombineMode.Intersect);
      g.DrawImage(thumb, imgRect);
      g.Clip = prevClip;
     }
     using (var pen = new Pen(captured ? ModernTheme.Accent : Color.FromArgb(160, ModernTheme.Border), captured ? 2f : 1.2f))
      g.DrawPath(pen, cp);
    }
    Present(frame, new Point(cx - canvasW / 2, cy - canvasH / 2));
   }
  }
  protected override void Dispose(bool disposing) {
   if (disposing && thumb != null) thumb.Dispose();
   base.Dispose(disposing);
  }
 }

 internal sealed class BlackHoleVortex : LayeredOverlay {
  readonly Bitmap sourceBmp;
  readonly Rectangle canvasBounds;
  readonly RectangleF localStartRect;
  readonly PointF localHole;
  readonly Color accent;
  readonly Action onComplete;
  readonly Timer timer = new Timer { Interval = 16 };
  readonly Stopwatch sw = Stopwatch.StartNew();
  readonly float durationMs = 780f;

  BlackHoleVortex(Bitmap image, Rectangle startScreenRect, Point ballCenter, Color accentColor, Action done) {
   // Keep crisp preview resolution matching the actual visible card size
   int w = Math.Max(48, Math.Min(480, startScreenRect.Width));
   int h = Math.Max(36, Math.Min(360, startScreenRect.Height));
   sourceBmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
   using (var g = Graphics.FromImage(sourceBmp)) {
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    using (var clip = ModernTheme.RoundRect(new Rectangle(0, 0, w, h), 10)) {
     g.SetClip(clip);
     g.DrawImage(image, 0, 0, w, h);
    }
   }

   int pad = 160;
   int minX = Math.Min(startScreenRect.Left, ballCenter.X) - pad;
   int minY = Math.Min(startScreenRect.Top, ballCenter.Y) - pad;
   int maxX = Math.Max(startScreenRect.Right, ballCenter.X) + pad;
   int maxY = Math.Max(startScreenRect.Bottom, ballCenter.Y) + pad;
   int cw = Math.Min(2200, Math.Max(420, maxX - minX));
   int ch = Math.Min(1500, Math.Max(420, maxY - minY));
   canvasBounds = new Rectangle(minX, minY, cw, ch);
   localStartRect = new RectangleF(startScreenRect.X - canvasBounds.X, startScreenRect.Y - canvasBounds.Y, startScreenRect.Width, startScreenRect.Height);
   localHole = new PointF(ballCenter.X - canvasBounds.X, ballCenter.Y - canvasBounds.Y);
   accent = accentColor;
   onComplete = done;
   Size = canvasBounds.Size;
   Location = canvasBounds.Location;
   timer.Tick += (a, b) => Step();
  }

  public static void Play(Bitmap image, Point dropPoint, Point ballCenter, Color accentColor, Action onComplete = null, Rectangle? exactStartRect = null) {
   if (image == null) { if (onComplete != null) onComplete(); return; }
   Rectangle startRect;
   if (exactStartRect.HasValue && exactStartRect.Value.Width >= 24 && exactStartRect.Value.Height >= 24) {
    startRect = exactStartRect.Value;
   } else {
    double k = Math.Min(1.0, 220.0 / Math.Max(1, Math.Max(image.Width, image.Height)));
    int rw = Math.Max(64, (int)Math.Round(image.Width * k));
    int rh = Math.Max(48, (int)Math.Round(image.Height * k));
    // If dropped right on top of ball, offset slightly upward-left so the funnel pull is clearly visible
    int sx = dropPoint.X, sy = dropPoint.Y;
    if (Math.Abs(sx - ballCenter.X) + Math.Abs(sy - ballCenter.Y) < 48) { sx -= 95; sy -= 85; }
    startRect = new Rectangle(sx - rw / 2, sy - rh / 2, rw, rh);
   }
   var v = new BlackHoleVortex(image, startRect, ballCenter, accentColor, onComplete);
   v.Show();
   v.Step();
   v.timer.Start();
  }

  internal static Bitmap RenderFrameSample(Bitmap source, Color accentColor, float progress) {
   int cw = 720, ch = 460;
   var startR = new RectangleF(60, 48, 340, 210);
   var hole = new PointF(560, 320);
   using (var prep = new Bitmap(340, 210, PixelFormat.Format32bppPArgb)) {
    using (var gp = Graphics.FromImage(prep)) {
     gp.InterpolationMode = InterpolationMode.HighQualityBicubic;
     using (var clip = ModernTheme.RoundRect(new Rectangle(0, 0, 340, 210), 10)) {
      gp.SetClip(clip);
      gp.DrawImage(source, 0, 0, 340, 210);
     }
    }
    var outBmp = new Bitmap(cw, ch, PixelFormat.Format32bppPArgb);
    // Composite on dark desktop backdrop for clear visual QA inspection
    using (var bg = Graphics.FromImage(outBmp)) bg.Clear(Color.FromArgb(18, 20, 26));
    using (var layer = new Bitmap(cw, ch, PixelFormat.Format32bppPArgb)) {
     DrawVortexFrame(layer, prep, startR, hole, accentColor, progress);
     using (var g = Graphics.FromImage(outBmp)) g.DrawImageUnscaled(layer, 0, 0);
    }
    return outBmp;
   }
  }

  void Step() {
   float t = Math.Min(1f, sw.ElapsedMilliseconds / durationMs);
   using (var frame = new Bitmap(canvasBounds.Width, canvasBounds.Height, PixelFormat.Format32bppPArgb)) {
    DrawVortexFrame(frame, sourceBmp, localStartRect, localHole, accent, t);
    Present(frame, canvasBounds.Location);
   }
   if (t >= 1f) {
    timer.Stop();
    var cb = onComplete;
    Close(); Dispose();
    if (cb != null) cb();
   }
  }

  static PointF Lerp(PointF a, PointF b, float t) { return new PointF(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t); }

  // Maps a point from initial screenshot into the curved gravitational funnel toward the black hole singularity
  static PointF WarpPoint(PointF orig, PointF imgCenter, PointF hole, float sliceProgress, float swirlSign) {
   if (sliceProgress <= 0f) return orig;
   float p = Math.Min(1f, sliceProgress);
   // Smooth accelerating gravitational pull
   float travel = (float)Math.Pow(p, 2.05);
   // Pinch width rapidly into a glowing stream as it nears the event horizon
   float pinch = Math.Max(0.015f, (float)Math.Pow(1.0 - p, 1.85));

   // Vector from image center to hole, plus a graceful perpendicular gravitational bend
   float vx = hole.X - imgCenter.X, vy = hole.Y - imgCenter.Y;
   float dist = Math.Max(1f, (float)Math.Sqrt(vx * vx + vy * vy));
   float nx = -vy / dist * swirlSign, ny = vx / dist * swirlSign;
   float bendAmp = Math.Min(135f, dist * 0.34f);

   // Curved center spine (quadratic Bezier from imgCenter -> bent control -> hole)
   var ctrl = new PointF((imgCenter.X + hole.X) * 0.5f + nx * bendAmp, (imgCenter.Y + hole.Y) * 0.5f + ny * bendAmp);
   float inv = 1f - travel;
   var spine = new PointF(
    inv * inv * imgCenter.X + 2f * inv * travel * ctrl.X + travel * travel * hole.X,
    inv * inv * imgCenter.Y + 2f * inv * travel * ctrl.Y + travel * travel * hole.Y
   );

   // Local offset from image center, rotated gently into the vortex & pinched into the funnel throat
   float ox = (orig.X - imgCenter.X) * pinch;
   float oy = (orig.Y - imgCenter.Y) * pinch;
   double spin = swirlSign * Math.Pow(p, 1.7) * 2.15;
   float cos = (float)Math.Cos(spin), sin = (float)Math.Sin(spin);
   float rx = ox * cos - oy * sin;
   float ry = ox * sin + oy * cos;
   return new PointF(spine.X + rx, spine.Y + ry);
  }

  static void DrawVortexFrame(Bitmap frame, Bitmap src, RectangleF startRect, PointF hole, Color accent, float t) {
   float hx = hole.X, hy = hole.Y;
   var imgCenter = new PointF(startRect.X + startRect.Width * 0.5f, startRect.Y + startRect.Height * 0.5f);
   float swirlSign = imgCenter.X <= hx ? 1f : -1f;
   Color brightCore = ControlPaint.Light(accent, 0.55f);

   using (var g = Graphics.FromImage(frame)) {
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    g.Clear(Color.Transparent);

    // Phase envelopes
    float openEnv = t < 0.16f ? (t / 0.16f) : (t > 0.84f ? Math.Max(0f, (1f - t) / 0.16f) : 1f);
    openEnv = (float)Math.Sin(openEnv * Math.PI * 0.5);
    float swallowSurge = t > 0.25f && t < 0.85f ? (float)Math.Sin(((t - 0.25f) / 0.60f) * Math.PI) : 0f;

    // 1. Back half of tilted luminous accretion disk & deep gravitational aura
    if (openEnv > 0.01f) {
     float auraR = (68f + 34f * swallowSurge) * openEnv;
     using (var gp = new GraphicsPath()) {
      gp.AddEllipse(hx - auraR, hy - auraR, auraR * 2, auraR * 2);
      using (var pgb = new PathGradientBrush(gp)) {
       pgb.CenterColor = Color.FromArgb((int)(195 * openEnv), accent);
       pgb.SurroundColors = new[] { Color.FromArgb(0, accent) };
       pgb.FocusScales = new PointF(0.28f, 0.28f);
       g.FillPath(pgb, gp);
      }
     }
     DrawAccretionDisk(g, hx, hy, accent, brightCore, openEnv, swallowSurge, t, true);
    }

    // 2. 64-Slice Fluid Curved Funnel Mesh with Smooth Clipped Silhouette (zero jagged stair-step edges)
    if (t < 0.82f) {
     int slices = 64;
     bool horizontalFlow = Math.Abs(hx - imgCenter.X) >= Math.Abs(hy - imgCenter.Y);
     bool reverseOrder = horizontalFlow ? (hx > imgCenter.X) : (hy > imgCenter.Y);

     var topPts = new PointF[slices + 1];
     var botPts = new PointF[slices + 1];
     var ps = new float[slices + 1];
     int activeStart = -1, activeEnd = -1;

     for (int k = 0; k <= slices; k++) {
      float u = (float)k / slices;
      float leadFactor = reverseOrder ? (1f - u) : u;
      float delay = leadFactor * 0.34f;
      float p = Math.Max(0f, Math.Min(1f, (t - delay) / 0.46f));
      ps[k] = p;
      if (horizontalFlow) {
       float x = startRect.Left + startRect.Width * u;
       topPts[k] = WarpPoint(new PointF(x, startRect.Top), imgCenter, hole, p, swirlSign);
       botPts[k] = WarpPoint(new PointF(x, startRect.Bottom), imgCenter, hole, p, swirlSign);
      } else {
       float y = startRect.Top + startRect.Height * u;
       topPts[k] = WarpPoint(new PointF(startRect.Left, y), imgCenter, hole, p, swirlSign);
       botPts[k] = WarpPoint(new PointF(startRect.Right, y), imgCenter, hole, p, swirlSign);
      }
      if (p < 0.992f) {
       if (activeStart < 0) activeStart = k;
       activeEnd = k;
      }
     }

     if (activeStart >= 0 && activeEnd > activeStart) {
      int segCount = activeEnd - activeStart + 1;
      var outline = new PointF[segCount * 2];
      for (int i = 0; i < segCount; i++) outline[i] = topPts[activeStart + i];
      for (int i = 0; i < segCount; i++) outline[segCount + i] = botPts[activeEnd - i];

      var clipState = g.Save();
      using (var funnelClip = new GraphicsPath()) {
       funnelClip.AddPolygon(outline);
       g.SetClip(funnelClip, CombineMode.Intersect);

       for (int i = 0; i < slices; i++) {
        int sIdx = reverseOrder ? i : (slices - 1 - i);
        if (sIdx < activeStart || sIdx >= activeEnd) continue;
        float p0 = ps[sIdx], p1 = ps[sIdx + 1];
        if (p0 >= 0.992f && p1 >= 0.992f) continue;

        float u0 = (float)sIdx / slices;
        float u1 = (float)(sIdx + 1) / slices;
        PointF tl0 = topPts[sIdx], tr0 = topPts[sIdx + 1], bl0 = botPts[sIdx], br0 = botPts[sIdx + 1];
        // Match average height vector & tiny overlap so consecutive slices fuse invisibly inside the clipped silhouette
        PointF avgSide = new PointF(((bl0.X - tl0.X) + (br0.X - tr0.X)) * 0.5f, ((bl0.Y - tl0.Y) + (br0.Y - tr0.Y)) * 0.5f);
        PointF stepVec = new PointF((tr0.X - tl0.X) * 0.08f, (tr0.Y - tl0.Y) * 0.08f);
        PointF dTL = new PointF(tl0.X - stepVec.X, tl0.Y - stepVec.Y);
        PointF dTR = new PointF(tr0.X + stepVec.X, tr0.Y + stepVec.Y);
        PointF dBL = new PointF(dTL.X + avgSide.X, dTL.Y + avgSide.Y);

        RectangleF srcSlice = horizontalFlow
         ? new RectangleF(src.Width * u0, 0, Math.Max(0.5f, src.Width * (u1 - u0)), src.Height)
         : new RectangleF(0, src.Height * u0, src.Width, Math.Max(0.5f, src.Height * (u1 - u0)));

        float avgP = (p0 + p1) * 0.5f;
        float alpha = avgP > 0.72f ? Math.Max(0f, 1f - (avgP - 0.72f) / 0.28f) : 1f;
        if (alpha <= 0.02f) continue;

        using (var ia = new ImageAttributes()) {
         ia.SetWrapMode(WrapMode.TileFlipXY);
         if (alpha < 0.99f) ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
         g.DrawImage(src, new[] { dTL, dTR, dBL }, srcSlice, GraphicsUnit.Pixel, ia);
        }
       }
      }
      g.Restore(clipState);

      // Luminous smooth energy streaks hugging both top & bottom pulled funnel edges
      for (int sIdx = activeStart; sIdx < activeEnd; sIdx++) {
       float avgP = (ps[sIdx] + ps[sIdx + 1]) * 0.5f;
       if (avgP > 0.05f && avgP < 0.96f) {
        int edgeAlpha = (int)(175 * Math.Sin(Math.PI * avgP));
        using (var ep = new Pen(Color.FromArgb(edgeAlpha, brightCore), 1.8f)) {
         ep.StartCap = LineCap.Round; ep.EndCap = LineCap.Round;
         g.DrawLine(ep, topPts[sIdx], topPts[sIdx + 1]);
        }
        using (var ep2 = new Pen(Color.FromArgb((int)(edgeAlpha * 0.65f), accent), 1.4f)) {
         ep2.StartCap = LineCap.Round; ep2.EndCap = LineCap.Round;
         g.DrawLine(ep2, botPts[sIdx], botPts[sIdx + 1]);
        }
       }
      }
     }
    }

    // 3. Pure Pitch-Black Event Horizon Singularity + Razor-Sharp Photon Ring + Front Accretion Arc
    if (openEnv > 0.01f) {
     float coreR = (17f + 7f * swallowSurge) * openEnv;
     // Pitch-black singularity core
     using (var coreBrush = new SolidBrush(Color.FromArgb((int)(250 * openEnv), 4, 5, 10)))
      g.FillEllipse(coreBrush, hx - coreR, hy - coreR, coreR * 2, coreR * 2);

     // Outer warm/accent glow halo right outside event horizon
     using (var haloPen = new Pen(Color.FromArgb((int)(210 * openEnv), accent), 4.2f * openEnv))
      g.DrawEllipse(haloPen, hx - coreR - 1.5f, hy - coreR - 1.5f, (coreR + 1.5f) * 2, (coreR + 1.5f) * 2);

     // Crisp white-hot photon ring (the signature Interstellar Gargantua look!)
     using (var photonPen = new Pen(Color.FromArgb((int)(245 * openEnv), 255, 252, 244), 1.7f))
      g.DrawEllipse(photonPen, hx - coreR, hy - coreR, coreR * 2, coreR * 2);

     // Front luminous accretion ribbon crossing over the singularity
     DrawAccretionDisk(g, hx, hy, accent, brightCore, openEnv, swallowSurge, t, false);

     // 26 high-speed infalling glowing stardust streaks
     for (int i = 0; i < 26; i++) {
      float phase = ((t * 1.45f) + (i * 0.091f)) % 1f;
      double ang = i * 1.13 + phase * 4.8 * swirlSign;
      float r1 = (115f - 98f * (float)Math.Pow(phase, 1.45)) * openEnv;
      float r2 = Math.Max(coreR * 0.6f, r1 - 14f * (0.4f + phase));
      float x1 = hx + (float)(Math.Cos(ang) * r1), y1 = hy + (float)(Math.Sin(ang) * r1);
      float x2 = hx + (float)(Math.Cos(ang + 0.16 * swirlSign) * r2), y2 = hy + (float)(Math.Sin(ang + 0.16 * swirlSign) * r2);
      int pa = Math.Max(0, Math.Min(235, (int)(225 * Math.Sin(phase * Math.PI) * openEnv)));
      using (var pp = new Pen(Color.FromArgb(pa, i % 3 == 0 ? Color.White : brightCore), i % 2 == 0 ? 1.8f : 1.2f)) {
       pp.StartCap = LineCap.Round; pp.EndCap = LineCap.Round;
       g.DrawLine(pp, x1, y1, x2, y2);
      }
     }
    }

    // 4. Soft Anamorphic Lens Flare & Twin Shockwave Ripples on Swallow Completion (0.68 -> 1.0)
    if (t > 0.68f) {
     float rp = (t - 0.68f) / 0.32f;
     float flash = (float)Math.Sin(Math.Min(1f, rp * 1.65f) * Math.PI);
     if (flash > 0.02f) {
      var fs = g.Save();
      g.TranslateTransform(hx, hy);
      g.RotateTransform(-22f + t * 26f);
      float flareW = 68f * flash, flareH = 9f * flash;
      using (var fgp = new GraphicsPath()) {
       fgp.AddEllipse(-flareW, -flareH, flareW * 2, flareH * 2);
       using (var fbr = new PathGradientBrush(fgp)) {
        fbr.CenterColor = Color.FromArgb((int)(235 * flash), 255, 252, 245);
        fbr.SurroundColors = new[] { Color.FromArgb(0, brightCore) };
        fbr.FocusScales = new PointF(0.18f, 0.18f);
        g.FillPath(fbr, fgp);
       }
      }
      float glowR = 26f * flash;
      using (var ggp = new GraphicsPath()) {
       ggp.AddEllipse(-glowR, -glowR, glowR * 2, glowR * 2);
       using (var gbr = new PathGradientBrush(ggp)) {
        gbr.CenterColor = Color.FromArgb((int)(210 * flash), Color.White);
        gbr.SurroundColors = new[] { Color.FromArgb(0, accent) };
        gbr.FocusScales = new PointF(0.12f, 0.12f);
        g.FillPath(gbr, ggp);
       }
      }
      g.Restore(fs);
     }
     float rOut = 18f + 74f * (1f - (float)Math.Pow(1f - rp, 2.6));
     int aOut = Math.Max(0, (int)(210 * (1f - rp)));
     using (var pen1 = new Pen(Color.FromArgb(aOut, accent), Math.Max(1f, 3.0f * (1f - rp))))
      g.DrawEllipse(pen1, hx - rOut, hy - rOut, rOut * 2, rOut * 2);
     if (rp > 0.15f) {
      float rp2 = (rp - 0.15f) / 0.85f;
      float rIn = 14f + 50f * (1f - (float)Math.Pow(1f - rp2, 2.2));
      using (var pen2 = new Pen(Color.FromArgb((int)(145 * (1f - rp2)), 255, 250, 240), 1.4f))
       g.DrawEllipse(pen2, hx - rIn, hy - rIn, rIn * 2, rIn * 2);
     }
    }
   }
  }

  static void DrawAccretionDisk(Graphics g, float hx, float hy, Color accent, Color brightCore, float env, float surge, float t, bool backHalf) {
   var saved = g.Save();
   g.TranslateTransform(hx, hy);
   g.RotateTransform(-22f + t * 26f);
   float rx = (54f + 22f * surge) * env;
   float ry = (15f + 7f * surge) * env;
   float startDeg = backHalf ? 180f : 0f;
   using (var wide = new Pen(Color.FromArgb((int)(135 * env), accent), 8f * env)) {
    wide.StartCap = LineCap.Round; wide.EndCap = LineCap.Round;
    g.DrawArc(wide, -rx, -ry, rx * 2, ry * 2, startDeg, 180f);
   }
   using (var mid = new Pen(Color.FromArgb((int)(225 * env), brightCore), 3.4f * env)) {
    mid.StartCap = LineCap.Round; mid.EndCap = LineCap.Round;
    g.DrawArc(mid, -rx * 0.92f, -ry * 0.90f, rx * 1.84f, ry * 1.80f, startDeg + 8f, 164f);
   }
   using (var hot = new Pen(Color.FromArgb((int)(210 * env), 255, 252, 245), 1.5f * env)) {
    hot.StartCap = LineCap.Round; hot.EndCap = LineCap.Round;
    g.DrawArc(hot, -rx * 0.78f, -ry * 0.72f, rx * 1.56f, ry * 1.44f, startDeg + 18f, 144f);
   }
   g.Restore(saved);
  }

  protected override void Dispose(bool disposing) {
   if (disposing) { timer.Stop(); timer.Dispose(); if (sourceBmp != null) sourceBmp.Dispose(); }
   base.Dispose(disposing);
  }
 }
}

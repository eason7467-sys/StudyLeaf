using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace StudyLeaf {
 internal sealed class FloatingBall : Form {
  readonly HostWindow host;
  readonly ToolTip tip = new ToolTip();
  readonly Timer flash = new Timer { Interval = 2400 };
  readonly Timer swallow = new Timer { Interval = 16 };
  readonly Timer pulseTimer = new Timer { Interval = 40 };
  readonly Stopwatch clock = Stopwatch.StartNew();
  readonly ContextMenuStrip quickMenu = new ContextMenuStrip { ShowImageMargin = false };
  readonly BallZone open, mic;
  BallToast toast;
  Bitmap swallowedImage;
  string notice = "", pendingIntakeNotice = "", lastSignal = "";
  bool recording, dropHover, moving, drag;
  Point origin, start;
  float motion = 1f, dropX = 56f, dropY = 22f, pulsePhase = 0f;

  internal string NoticeText { get { return notice; } }
  internal string LastSignalMessage { get { return lastSignal; } }
  protected override bool ShowWithoutActivation { get { return true; } }

  public FloatingBall(HostWindow h) {
   host = h;
   AutoScaleMode = AutoScaleMode.None;
   Text = "随课 · 采集";
   FormBorderStyle = FormBorderStyle.None;
   ShowInTaskbar = false; TopMost = true;
   Size = new Size(126, 46);
   BackColor = ModernTheme.Surface;
   Cursor = Cursors.Hand;

   var snap = CapturePixels.MonitorAtCursor();
   Location = new Point(snap.Work.Right - Width - 28, snap.Work.Bottom - Height - 92);
   ApplyPillRegion();

   open = new BallZone(this, false) { Bounds = new Rectangle(0, 0, 82, 46), AccessibleName = "打开随课" };
   mic = new BallZone(this, true) { Bounds = new Rectangle(82, 0, 44, 46), AccessibleName = "开始录音" };
   Controls.Add(open); Controls.Add(mic);
   tip.SetToolTip(open, "点开随课 · 拖入截图或照片 · 拖动可移动");
   tip.SetToolTip(mic, "点一下开始录音");

   open.MouseDown += (a, b) => { if (b.Button == MouseButtons.Left) { drag = true; moving = false; origin = Location; start = Cursor.Position; open.Capture = true; } };
   open.MouseMove += (a, b) => {
    if (!drag) return;
    var pt = Cursor.Position; int dx = pt.X - start.X, dy = pt.Y - start.Y;
    if (Math.Abs(dx) + Math.Abs(dy) > 5) moving = true;
    if (moving) Location = new Point(origin.X + dx, origin.Y + dy);
   };
   open.MouseUp += (a, b) => {
    if (!drag) return;
    drag = false; open.Capture = false;
    if (b.Button == MouseButtons.Left && !moving) host.ShowDesk();
   };
   mic.MouseClick += (a, b) => { if (b.Button == MouseButtons.Left) host.ToggleRecord(); };

   foreach (Control c in new Control[] { this, open, mic }) {
    c.AllowDrop = true;
    c.DragEnter += (a, b) => { host.DragFilter(a, b); dropHover = b.Effect != DragDropEffects.None; open.Invalidate(); mic.Invalidate(); };
    c.DragOver += (a, b) => { host.DragFilter(a, b); bool yes = b.Effect != DragDropEffects.None; if (yes != dropHover) { dropHover = yes; open.Invalidate(); mic.Invalidate(); } };
    c.DragLeave += (a, b) => ClearDropHover();
    c.DragDrop += DropIntoBall;
   }

   swallow.Tick += (a, b) => {
    motion = Math.Min(1f, clock.ElapsedMilliseconds / 260f);
    if (motion >= 1f) {
     swallow.Stop();
     if (swallowedImage != null) { swallowedImage.Dispose(); swallowedImage = null; }
     var doneMsg = String.IsNullOrEmpty(pendingIntakeNotice) ? (String.IsNullOrEmpty(host.LastCaptureNotice) ? "已收下" : host.LastCaptureNotice) : pendingIntakeNotice;
     pendingIntakeNotice = "";
     Signal(doneMsg, false);
    }
    open.Invalidate();
   };
   pulseTimer.Tick += (a, b) => {
    if (!recording) { pulseTimer.Stop(); return; }
    pulsePhase = (pulsePhase + 0.14f) % (float)(Math.PI * 2);
    mic.Invalidate();
   };

   quickMenu.Font = ModernTheme.UiFont(9.5f);
   quickMenu.Renderer = new ModernMenuRenderer();
   quickMenu.Items.Add("粘贴图片", null, (a, b) => host.PasteFromBall());
   quickMenu.Items.Add("框选截图", null, async (a, b) => await host.ScreenshotFromBall());
   quickMenu.Items.Add(new ToolStripSeparator());
   quickMenu.Items.Add("打开随课主窗", null, (a, b) => host.ShowDesk());
   foreach (Control hit in new Control[] { this, open, mic }) {
    hit.MouseUp += (a, b) => { if (b.Button == MouseButtons.Right) OpenQuickMenu(); };
   }
   flash.Tick += (a, b) => { flash.Stop(); notice = ""; if (toast != null && !toast.IsDisposed) toast.Hide(); open.Invalidate(); };
  }

  void ApplyPillRegion() {
   var old = Region;
   using (var p = ModernTheme.RoundRect(new Rectangle(0, 0, Width, Height), Height / 2)) Region = new Region(p);
   if (old != null) old.Dispose();
  }

  public void RefreshTheme() {
   BackColor = ModernTheme.Surface;
   quickMenu.BackColor = ModernTheme.Surface;
   quickMenu.ForeColor = ModernTheme.Ink;
   open.Invalidate(); mic.Invalidate();
   if (toast != null && !toast.IsDisposed) toast.Invalidate();
  }

  internal void OpenQuickMenu() {
   RefreshTheme();
   var snap = CapturePixels.MonitorAt(new Point(Left + Width / 2, Top + Height / 2));
   var work = snap.Work;
   var need = quickMenu.GetPreferredSize(Size.Empty);
   int w = Math.Max(156, need.Width), h = Math.Max(100, need.Height);
   int x = Math.Max(work.Left + 6, Math.Min(Right - w, work.Right - w - 6));
   int y = Bottom + 8 + h <= work.Bottom - 6 ? Bottom + 8 : Math.Max(work.Top + 6, Top - h - 8);
   if (quickMenu.Visible) quickMenu.Close();
   quickMenu.Show(new Point(x, y));
  }

  void ClearDropHover() { dropHover = false; open.Invalidate(); mic.Invalidate(); }

  internal void SetGravityHover(bool active) {
   if (dropHover == active) return;
   dropHover = active;
   open.Invalidate(); mic.Invalidate();
  }

  internal void DropIntoBall(object sender, DragEventArgs e) {
   ClearDropHover();
   if (e.Effect == DragDropEffects.None) return;
   int before = host.ImageCaptureVersion;
   host.DragImport(sender, e);
   if (host.ImageCaptureVersion == before) return;
   var thumb = host.ReadDropPreview();
   var savedNotice = String.IsNullOrEmpty(host.LastCaptureNotice) ? "已收下" : host.LastCaptureNotice;
   if (thumb == null) { Signal(savedNotice, false); return; }
   PlayBlackHoleIntake(thumb, new Point(e.X, e.Y), savedNotice);
  }

  public void PlayBlackHoleIntake(Bitmap image, Point dropScreenPt, string savedNotice = null, Rectangle? exactStartRect = null) {
   var doneMsg = String.IsNullOrEmpty(savedNotice) ? (String.IsNullOrEmpty(host.LastCaptureNotice) ? "已收下" : host.LastCaptureNotice) : savedNotice;
   var center = new Point(Left + Width / 2, Top + Height / 2);
   notice = ""; flash.Stop();
   if (toast != null && !toast.IsDisposed) toast.Hide();
   open.Invalidate();
   BlackHoleVortex.Play(image, dropScreenPt, center, ModernTheme.Accent, () => {
    if (image != null) image.Dispose();
    if (!IsDisposed) Signal(doneMsg, false);
   }, exactStartRect);
  }

  public void PlayIntake(Bitmap image, Point pt, string savedNotice = null) {
   PlayBlackHoleIntake(image, PointToScreen(pt), savedNotice);
  }

  public void Signal(string msg, bool warning) {
   if (swallow.Enabled && !warning && recording == host.RecordingNow) return;
   var text = msg ?? ""; lastSignal = text;
   recording = host.RecordingNow;
   if (recording && !pulseTimer.Enabled) pulseTimer.Start();
   if (!recording && pulseTimer.Enabled) pulseTimer.Stop();
   mic.AccessibleName = recording ? "结束录音" : "开始录音";
   tip.SetToolTip(mic, recording ? "点一下结束录音" : "点一下开始录音");
   bool saved = !recording && !warning && (text.StartsWith("已收下", StringComparison.Ordinal) || text.StartsWith("已收到", StringComparison.Ordinal));
   notice = recording ? "录音中" : saved ? "已收下" : warning ? "请查看" : "";
   tip.SetToolTip(open, text);
   open.Invalidate(); mic.Invalidate(); flash.Stop();
   if (saved && Visible && !IsDisposed) {
    if (toast == null || toast.IsDisposed) toast = new BallToast();
    toast.ShowMessage(text, Bounds);
   } else if (toast != null && !toast.IsDisposed) toast.Hide();
   if (!recording && notice.Length > 0) flash.Start();
  }

  protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible && toast != null && !toast.IsDisposed) toast.Hide(); }
  protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); if (toast != null && !toast.IsDisposed && toast.Visible) toast.PlaceNear(Bounds); }
  protected override void Dispose(bool disposing) {
   if (disposing) {
    swallow.Stop(); swallow.Dispose();
    pulseTimer.Stop(); pulseTimer.Dispose();
    flash.Stop(); flash.Dispose();
    tip.Dispose(); quickMenu.Dispose();
    if (toast != null && !toast.IsDisposed) { toast.Close(); toast.Dispose(); }
    toast = null;
    if (swallowedImage != null) { swallowedImage.Dispose(); swallowedImage = null; }
   }
   base.Dispose(disposing);
  }

  void PaintIntake(Graphics g) {
   if (swallowedImage == null || motion >= 1f) return;
   float t = motion, e = 1f - (float)Math.Pow(1 - t, 3);
   float x = dropX + (22 - dropX) * e;
   float y = dropY + (23 - dropY) * e - 3f * (float)Math.Sin(Math.PI * t);
   float size = 28f * (1 - e) + 4f * e;
   float scale = size / Math.Max(swallowedImage.Width, swallowedImage.Height);
   var rect = new RectangleF(x - swallowedImage.Width * scale * 0.5f, y - swallowedImage.Height * scale * 0.5f, swallowedImage.Width * scale, swallowedImage.Height * scale);
   using (var ring = new Pen(Color.FromArgb(Math.Max(16, (int)(220 * (1 - t))), ModernTheme.Accent), 1.5f))
    g.DrawEllipse(ring, 22 - 6 - 7 * e, 23 - 6 - 7 * e, 12 + 14 * e, 12 + 14 * e);
   g.InterpolationMode = InterpolationMode.HighQualityBicubic;
   g.DrawImage(swallowedImage, rect);
  }

  sealed class BallZone : Control {
   readonly FloatingBall parent; readonly bool isMic; bool hover;
   public BallZone(FloatingBall owner, bool mic) {
    parent = owner; isMic = mic; Cursor = Cursors.Hand;
    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
   }
   protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
   protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
   protected override void OnPaint(PaintEventArgs e) {
    var g = e.Graphics;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    Color bg = parent.dropHover ? Color.FromArgb(ModernTheme.IsDark ? 36 : 238, ModernTheme.IsDark ? 45 : 242, ModernTheme.IsDark ? 68 : 255)
     : hover ? ModernTheme.Elevated : ModernTheme.Surface;
    g.Clear(bg);
    // Draw subtle outer capsule ring aligned across the whole pill
    int fullX = isMic ? -parent.open.Width : 0;
    using (var pill = ModernTheme.RoundRect(new Rectangle(fullX + 1, 1, parent.Width - 3, parent.Height - 3), (parent.Height - 2) / 2))
    using (var borderPen = new Pen(parent.dropHover ? ModernTheme.Accent : ModernTheme.Border, parent.dropHover ? 1.6f : 1.1f))
     g.DrawPath(borderPen, pill);

    if (isMic) {
     using (var sep = new Pen(ModernTheme.Border, 1f)) g.DrawLine(sep, 0, 11, 0, Height - 11);
     if (parent.recording) {
      float glow = 0.5f + 0.5f * (float)Math.Sin(parent.pulsePhase);
      int alpha = 35 + (int)(55 * glow);
      using (var halo = new SolidBrush(Color.FromArgb(alpha, ModernTheme.Danger))) g.FillEllipse(halo, 9, 10, 26, 26);
      using (var fill = new SolidBrush(ModernTheme.Danger))
      using (var stop = ModernTheme.RoundRect(new Rectangle(15, 16, 14, 14), 4)) g.FillPath(fill, stop);
      return;
     }
     using (var p = new Pen(hover ? ModernTheme.Ink : ModernTheme.Muted, 1.6f)) {
      using (var capsule = ModernTheme.RoundRect(new Rectangle(17, 11, 9, 14), 4)) g.DrawPath(p, capsule);
      g.DrawArc(p, 14, 15, 15, 15, 0, 180);
      g.DrawLine(p, 21, 30, 21, 34);
      g.DrawLine(p, 17, 34, 25, 34);
     }
    } else {
     string label = parent.dropHover ? "松手吸入" : parent.notice.Length > 0 ? parent.notice : "随课";
     if (parent.notice.Length == 0 && !parent.dropHover) {
      // Minimal accent dot + crisp leaf mark
      using (var dot = new SolidBrush(ModernTheme.Accent)) g.FillEllipse(dot, 16, 18, 10, 10);
      using (var hi = new SolidBrush(Color.FromArgb(90, Color.White))) g.FillEllipse(hi, 18, 20, 4, 4);
     }
     Color fg = parent.dropHover ? ModernTheme.Accent : (parent.recording ? ModernTheme.Danger : (parent.notice == "已收下" ? ModernTheme.Accent : ModernTheme.Ink));
     var textRect = parent.notice.Length > 0 || parent.dropHover ? new Rectangle(8, 0, Width - 10, Height) : new Rectangle(33, 0, Width - 35, Height);
     var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | (parent.notice.Length > 0 || parent.dropHover ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left);
     using (var f = ModernTheme.UiFont(9.2f, true)) TextRenderer.DrawText(g, label, f, textRect, fg, flags);
     parent.PaintIntake(g);
    }
   }
  }

  sealed class BallToast : Form {
   string text = "";
   protected override bool ShowWithoutActivation { get { return true; } }
   public BallToast() {
    AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None;
    ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
   }
   public void ShowMessage(string value, Rectangle anchor) {
    text = value ?? "";
    using (var f = ModernTheme.UiFont(9f, true)) {
     var measured = TextRenderer.MeasureText(text, f, new Size(340, 28), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
     Size = new Size(Math.Min(360, Math.Max(108, measured.Width + 28)), 34);
    }
    var old = Region;
    using (var path = ModernTheme.RoundRect(new Rectangle(0, 0, Width, Height), 10)) Region = new Region(path);
    if (old != null) old.Dispose();
    PlaceNear(anchor);
    if (!Visible) Show();
    Invalidate();
   }
   public void PlaceNear(Rectangle anchor) {
    var snap = CapturePixels.MonitorAt(new Point(anchor.Left + anchor.Width / 2, anchor.Top + anchor.Height / 2));
    var work = snap.Work;
    int x = Math.Max(work.Left + 8, Math.Min(anchor.Right - Width, work.Right - Width - 8));
    int y = anchor.Top - Height - 8 >= work.Top + 8 ? anchor.Top - Height - 8 : Math.Min(work.Bottom - Height - 8, anchor.Bottom + 8);
    Location = new Point(x, y);
   }
   protected override void OnPaint(PaintEventArgs e) {
    var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(ModernTheme.Surface);
    using (var pen = new Pen(ModernTheme.Border, 1f))
    using (var path = ModernTheme.RoundRect(new Rectangle(0, 0, Width - 1, Height - 1), 10)) g.DrawPath(pen, path);
    using (var dot = new SolidBrush(ModernTheme.Accent)) g.FillEllipse(dot, 11, (Height - 7) / 2, 7, 7);
    using (var f = ModernTheme.UiFont(9f, true))
     TextRenderer.DrawText(g, text, f, new Rectangle(24, 0, Width - 32, Height), ModernTheme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
   }
  }

  sealed class ModernMenuRenderer : ToolStripProfessionalRenderer {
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
    e.TextColor = ModernTheme.Ink; base.OnRenderItemText(e);
   }
   protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
    using (var p = new Pen(ModernTheme.Border)) e.Graphics.DrawLine(p, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2);
   }
  }
 }
}

using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows.Forms;
using System.Diagnostics;

class Setup {
 static void Extract(string dest) {
  Directory.CreateDirectory(dest);
  string tmp = Path.Combine(Path.GetTempPath(), "StudyLeaf-Payload-" + Guid.NewGuid().ToString("N") + ".zip");
  try {
   using (var src = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
   using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) src.CopyTo(dst);
   using (var archive = ZipFile.OpenRead(tmp)) {
    foreach (var entry in archive.Entries) {
     string outPath = Path.GetFullPath(Path.Combine(dest, entry.FullName));
     if (!outPath.StartsWith(Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase)) continue;
     if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(outPath); continue; }
     Directory.CreateDirectory(Path.GetDirectoryName(outPath));
     entry.ExtractToFile(outPath, true);
    }
   }
  } finally {
   if (File.Exists(tmp)) try { File.Delete(tmp); } catch { }
  }
 }
 static void Shortcut(string path, string bin) {
  var ws = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
  var shortcut = ws.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, ws, new object[] { path });
  var t = shortcut.GetType();
  t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { bin });
  t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(bin) });
  t.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { Path.Combine(Path.GetDirectoryName(bin), "StudyLeaf.ico") + ",0" });
  t.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "随课 4.0 · 学习工作台" });
  t.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, new object[0]);
 }
 [STAThread]
 static int Main(string[] a) {
  bool test = a.Length == 2 && a[0] == "--test-install";
  try {
   if (test) {
    string qa = Path.GetFullPath(a[1]), dir = Path.Combine(qa, "Program Files 随课");
    Extract(dir);
    string exe = Path.Combine(dir, "StudyLeaf.exe");
    Shortcut(Path.Combine(qa, "随课.lnk"), exe);
    var p = Process.Start(new ProcessStartInfo(exe, "--self-test \"" + Path.Combine(qa, "isolated-data") + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir });
    if (!p.WaitForExit(30000) || p.ExitCode != 0) throw new Exception("应用自测未通过。");
    File.WriteAllText(Path.Combine(qa, "result.txt"), "PASS");
    return 0;
   }
   Application.EnableVisualStyles();
   if (MessageBox.Show("安装随课 4.0（现代工作台版）到当前 Windows 账户，并创建桌面和开始菜单快捷方式？\n\n现有笔记和 AI 设置会自动继承，不会被覆盖。", "安装随课 4.0", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 2;
   string dest = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\StudyLeaf\4.0.0");
   Extract(dest);
   string bin = Path.Combine(dest, "StudyLeaf.exe");
   Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "随课.lnk"), bin);
   Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "随课.lnk"), bin);
   MessageBox.Show("安装完成。从桌面打开「随课」即可使用。首次配置 AI 时，点击左下角「设置」填写自己的整理密钥。", "随课 4.0", MessageBoxButtons.OK, MessageBoxIcon.Information);
   return 0;
  } catch (Exception e) {
   if (test) { Directory.CreateDirectory(a[1]); File.WriteAllText(Path.Combine(a[1], "result.txt"), e.ToString()); }
   else MessageBox.Show(e.Message, "安装未完成", MessageBoxButtons.OK, MessageBoxIcon.Error);
   return 1;
  }
 }
}
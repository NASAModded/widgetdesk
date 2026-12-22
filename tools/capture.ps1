# Hides other app windows (keeping WidgetDesk visible) and captures the screen.
param(
    [string]$Out = "C:\Users\hydra\AppData\Local\Temp\opencode\desktop.png",
    [int]$CropX = -1, [int]$CropY = -1, [int]$CropW = 0, [int]$CropH = 0
)

$src = @'
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public class Shot {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public static string Cls(IntPtr h){var s=new StringBuilder(256);GetClassName(h,s,256);return s.ToString();}
  public static List<IntPtr> Hide(uint explorerPid, uint keepPid) {
    var list = new List<IntPtr>();
    EnumWindows((h,l) => {
      if (!IsWindowVisible(h)) return true;
      string c = Cls(h);
      if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" ||
          c == "Windows.UI.Core.CoreWindow" || c == "ApplicationManager_DesktopShellWindow" ||
          c == "XamlExplorerHostIslandWindow" || c.StartsWith("Shell_")) return true;
      uint pid; GetWindowThreadProcessId(h, out pid);
      if (pid == keepPid) return true;
      ShowWindow(h, 0); list.Add(h); return true;
    }, IntPtr.Zero);
    return list;
  }
  public static void Restore(List<IntPtr> l){ foreach (var h in l) ShowWindow(h, 5); }
}
'@
Add-Type -TypeDefinition $src -Language CSharp
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$explorer = Get-Process explorer -ErrorAction SilentlyContinue | Select-Object -First 1
$widget = Get-Process WidgetDesk -ErrorAction SilentlyContinue | Select-Object -First 1
$hidden = [Shot]::Hide(
    [uint32]$(if ($explorer) { $explorer.Id } else { 0 }),
    [uint32]$(if ($widget) { $widget.Id } else { 0 }))
Start-Sleep -Seconds 4

$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)

if ($CropW -gt 0) {
    $rect = New-Object System.Drawing.Rectangle($CropX, $CropY, $CropW, $CropH)
    $c = $bmp.Clone($rect, $bmp.PixelFormat)
    $c.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
    $c.Dispose()
} else {
    $bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
}

$g.Dispose(); $bmp.Dispose()
[Shot]::Restore($hidden)
"hid $($hidden.Count) windows -> $Out"

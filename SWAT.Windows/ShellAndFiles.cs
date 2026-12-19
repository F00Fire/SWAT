using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using SWAT.Core;

namespace SWAT.Windows
{
    /// <summary>Broadcasts WM_SETTINGCHANGE. Best effort: already-open Explorer windows may still need F5.</summary>
    public sealed class ShellNotifier : IShellNotifier
    {
        public void NotifySettingsChanged()
        {
            try
            {
                UIntPtr result;
                NativeMethods.SendMessageTimeout(NativeMethods.HWND_BROADCAST, NativeMethods.WM_SETTINGCHANGE,
                    UIntPtr.Zero, "ShellState", NativeMethods.SMTO_ABORTIFHUNG, 1500, out result);
                // Light/dark mode and taskbar changes listen for this one.
                NativeMethods.SendMessageTimeout(NativeMethods.HWND_BROADCAST, NativeMethods.WM_SETTINGCHANGE,
                    UIntPtr.Zero, "ImmersiveColorSet", NativeMethods.SMTO_ABORTIFHUNG, 1500, out result);
            }
            catch
            {
                // Notification is a courtesy. The registry change itself has already been verified.
            }
        }
    }

    /// <summary>Reads version info and embedded signature metadata. Never loads or runs the file.</summary>
    public sealed class FileInspector : IFileInspector
    {
        public FileFacts Inspect(string path)
        {
            var facts = new FileFacts();
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return facts;
                facts.Exists = true;

                try
                {
                    var vi = FileVersionInfo.GetVersionInfo(path);
                    if (!string.IsNullOrWhiteSpace(vi.CompanyName)) facts.Publisher = vi.CompanyName.Trim();
                }
                catch { }

                try
                {
                    var cert = X509Certificate.CreateFromSignedFile(path);
                    using (var c2 = new X509Certificate2(cert))
                        facts.SignerSubject = c2.GetNameInfo(X509NameType.SimpleName, false);
                }
                catch (CryptographicException) { /* not signed */ }
            }
            catch
            {
                // Inspection is informational; any failure just leaves fields empty.
            }
            return facts;
        }
    }
}

// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace SilkSongGodHome.Util
{
    /// <summary>
    /// Native Windows file and folder picker dialogs using Win32 P/Invoke (zero external dependencies).
    /// Lets players choose their Hollow Knight folder or Silksong .dat save file via an OS dialog
    /// instead of manually copying paths to the clipboard.
    /// </summary>
    public static class NativeFileDialogs
    {
        private const int MaxPathChars = 4096;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OpenFileNameW
        {
            public int lStructSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            public string lpstrFilter;
            public string lpstrCustomFilter;
            public int nMaxCustFilter;
            public int nFilterIndex;
            public IntPtr lpstrFile;
            public int nMaxFile;
            public IntPtr lpstrFileTitle;
            public int nMaxFileTitle;
            public string lpstrInitialDir;
            public string lpstrTitle;
            public int Flags;
            public short nFileOffset;
            public short nFileExtension;
            public string lpstrDefExt;
            public IntPtr lCustData;
            public IntPtr lpfnHook;
            public string lpTemplateName;
            public IntPtr pvReserved;
            public int dwReserved;
            public int FlagsEx;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct BrowseInfoW
        {
            public IntPtr hwndOwner;
            public IntPtr pidlRoot;
            public IntPtr pszDisplayName;
            public string lpszTitle;
            public uint ulFlags;
            public IntPtr lpfn;
            public IntPtr lParam;
            public int iImage;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetOpenFileNameW(ref OpenFileNameW ofn);

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetSaveFileNameW(ref OpenFileNameW ofn);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHBrowseForFolderW(ref BrowseInfoW bi);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SHGetPathFromIDListW(IntPtr pidl, IntPtr pszPath);

        [DllImport("ole32.dll")]
        private static extern void CoTaskMemFree(IntPtr pv);

        /// <summary>
        /// Opens a native Windows file selector and returns the chosen path, or null if cancelled.
        /// </summary>
        public static string PickSaveFile(string title)
        {
            string defaultDir = GuessSilksongSaveDirectory();
            return PickFile(
                title,
                "Silksong Save Files (*.dat)\0*.dat\0All Files (*.*)\0*.*\0\0",
                defaultDir);
        }

        public static string PickJsonFile(string title, string initialDir = null)
        {
            return PickFile(
                title ?? "Import Challenge Room JSON",
                "Challenge Room JSON (*.json)\0*.json\0All Files (*.*)\0*.*\0\0",
                initialDir);
        }

        public static string SaveJsonFile(string title, string defaultFileName, string initialDir = null)
        {
            string savedCwd = Environment.CurrentDirectory;
            IntPtr fileBuf = IntPtr.Zero;
            try
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;

                fileBuf = Marshal.AllocHGlobal(MaxPathChars * 2);
                string init = string.IsNullOrWhiteSpace(defaultFileName) ? "challenge.json" : defaultFileName.Trim();
                if (!init.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) init += ".json";
                char[] chars = init.ToCharArray();
                int copyLen = Math.Min(chars.Length, MaxPathChars - 1);
                for (int i = 0; i < copyLen; i++)
                    Marshal.WriteInt16(fileBuf, i * 2, chars[i]);
                Marshal.WriteInt16(fileBuf, copyLen * 2, 0);

                var ofn = new OpenFileNameW
                {
                    lStructSize = Marshal.SizeOf(typeof(OpenFileNameW)),
                    hwndOwner = GetActiveWindow(),
                    lpstrFilter = "Challenge Room JSON (*.json)\0*.json\0All Files (*.*)\0*.*\0\0",
                    nFilterIndex = 1,
                    lpstrFile = fileBuf,
                    nMaxFile = MaxPathChars,
                    lpstrInitialDir = (!string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir)) ? initialDir : null,
                    lpstrTitle = title ?? "Export Challenge Room JSON",
                    lpstrDefExt = "json",
                    // OFN_EXPLORER (0x80000) | OFN_PATHMUSTEXIST (0x800) | OFN_OVERWRITEPROMPT (0x2) | OFN_NOCHANGEDIR (0x8)
                    Flags = 0x0008080A
                };

                if (GetSaveFileNameW(ref ofn))
                {
                    string picked = Marshal.PtrToStringUni(fileBuf);
                    return string.IsNullOrWhiteSpace(picked) ? null : picked.Trim();
                }
                return null;
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome] Native save dialog warning: {ex.Message}");
                return null;
            }
            finally
            {
                if (fileBuf != IntPtr.Zero) Marshal.FreeHGlobal(fileBuf);
                try
                {
                    if (!string.IsNullOrEmpty(savedCwd) && Directory.Exists(savedCwd))
                        Environment.CurrentDirectory = savedCwd;
                }
                catch { }
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
        }

        public static string PickFile(string title, string filter, string initialDir = null)
        {
            string savedCwd = Environment.CurrentDirectory;
            IntPtr fileBuf = IntPtr.Zero;
            try
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;

                fileBuf = Marshal.AllocHGlobal(MaxPathChars * 2);
                Marshal.WriteInt16(fileBuf, 0);

                var ofn = new OpenFileNameW
                {
                    lStructSize = Marshal.SizeOf(typeof(OpenFileNameW)),
                    hwndOwner = GetActiveWindow(),
                    lpstrFilter = filter,
                    nFilterIndex = 1,
                    lpstrFile = fileBuf,
                    nMaxFile = MaxPathChars,
                    lpstrInitialDir = (!string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir)) ? initialDir : null,
                    lpstrTitle = title ?? "Select File",
                    // OFN_EXPLORER (0x80000) | OFN_FILEMUSTEXIST (0x1000) | OFN_PATHMUSTEXIST (0x800) | OFN_NOCHANGEDIR (0x8)
                    Flags = 0x00081808
                };

                if (GetOpenFileNameW(ref ofn))
                {
                    string picked = Marshal.PtrToStringUni(fileBuf);
                    return string.IsNullOrWhiteSpace(picked) ? null : picked.Trim();
                }
                return null;
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome] Native file picker warning: {ex.Message}");
                return null;
            }
            finally
            {
                if (fileBuf != IntPtr.Zero) Marshal.FreeHGlobal(fileBuf);
                try
                {
                    if (!string.IsNullOrEmpty(savedCwd) && Directory.Exists(savedCwd))
                        Environment.CurrentDirectory = savedCwd;
                }
                catch { }
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
        }

        /// <summary>
        /// Opens a native Windows folder selector dialog (or lets the user pick Hollow Knight's install folder)
        /// and returns the selected folder path, or null if cancelled.
        /// </summary>
        public static string PickFolder(string title)
        {
            string savedCwd = Environment.CurrentDirectory;
            IntPtr displayBuf = IntPtr.Zero;
            IntPtr pathBuf = IntPtr.Zero;
            IntPtr pidl = IntPtr.Zero;
            try
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;

                displayBuf = Marshal.AllocHGlobal(MaxPathChars * 2);
                pathBuf = Marshal.AllocHGlobal(MaxPathChars * 2);
                Marshal.WriteInt16(displayBuf, 0);
                Marshal.WriteInt16(pathBuf, 0);

                var bi = new BrowseInfoW
                {
                    hwndOwner = GetActiveWindow(),
                    pidlRoot = IntPtr.Zero,
                    pszDisplayName = displayBuf,
                    lpszTitle = title ?? "Select Hollow Knight Installation Folder",
                    // BIF_RETURNONLYFSDIRS (0x1) | BIF_NEWDIALOGSTYLE (0x40) | BIF_EDITBOX (0x10)
                    ulFlags = 0x00000051
                };

                pidl = SHBrowseForFolderW(ref bi);
                if (pidl != IntPtr.Zero && SHGetPathFromIDListW(pidl, pathBuf))
                {
                    string folder = Marshal.PtrToStringUni(pathBuf);
                    return string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
                }
                return null;
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome] Native folder picker warning: {ex.Message}");
                return null;
            }
            finally
            {
                if (pidl != IntPtr.Zero) CoTaskMemFree(pidl);
                if (displayBuf != IntPtr.Zero) Marshal.FreeHGlobal(displayBuf);
                if (pathBuf != IntPtr.Zero) Marshal.FreeHGlobal(pathBuf);
                try
                {
                    if (!string.IsNullOrEmpty(savedCwd) && Directory.Exists(savedCwd))
                        Environment.CurrentDirectory = savedCwd;
                }
                catch { }
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
        }

        private static string GuessSilksongSaveDirectory()
        {
            try
            {
                if (!string.IsNullOrEmpty(Application.persistentDataPath) && Directory.Exists(Application.persistentDataPath))
                    return Application.persistentDataPath;
            }
            catch { }

            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(userProfile))
                {
                    string candidate = Path.Combine(userProfile, "AppData", "LocalLow", "Team Cherry", "Hollow Knight Silksong");
                    if (Directory.Exists(candidate)) return candidate;
                }
            }
            catch { }
            return null;
        }
    }
}

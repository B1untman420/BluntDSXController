using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace BluntDSX;

/// <summary>Downloads the official ViGEmBus installer and starts it.</summary>
public static class DriverInstaller
{
    public const string ReleasesPage = "https://github.com/nefarius/ViGEmBus/releases/latest";
    const string LatestApi = "https://api.github.com/repos/nefarius/ViGEmBus/releases/latest";
    const string TrustedPrefix = "https://github.com/nefarius/ViGEmBus/releases/download/";

    /// <summary>Fetches the latest installer, checks it, runs it and waits for it to close.
    /// Throws <see cref="DriverInstallException"/> with a message fit to show the user.</summary>
    public static async Task InstallAsync(Action<string> progress)
    {
        string file;
        try
        {
            progress("Finding the latest driver…");
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("BluntDSX");

            string? url = null;
            using (var doc = JsonDocument.Parse(await http.GetStringAsync(LatestApi)))
            {
                foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
                {
                    string name = asset.GetProperty("name").GetString() ?? "";
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        url = asset.GetProperty("browser_download_url").GetString();
                        break;
                    }
                }
            }
            // Only ever run a file that came from the driver's own release page.
            if (url == null || !url.StartsWith(TrustedPrefix, StringComparison.Ordinal))
                throw new DriverInstallException("The driver's download page did not list an installer.");

            string dir = Path.Combine(Path.GetTempPath(), "BluntDSX");
            Directory.CreateDirectory(dir);
            file = Path.Combine(dir, "ViGEmBus_Setup.exe");

            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? 0;
            await using (var source = await response.Content.ReadAsStreamAsync())
            await using (var target = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long done = 0;
                int read, lastPercent = -1;
                while ((read = await source.ReadAsync(buffer)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read));
                    done += read;
                    int percent = total > 0 ? (int)(done * 100 / total) : -1;
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        progress(percent >= 0 ? $"Downloading… {percent}%" : "Downloading…");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException
                                       or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException)
        {
            throw new DriverInstallException("The driver could not be downloaded: " + ex.Message);
        }

        progress("Checking the download…");
        if (!HasValidSignature(file))
        {
            try { File.Delete(file); } catch (IOException) { }
            throw new DriverInstallException("The downloaded installer is not properly signed, so it was not run.");
        }

        progress("Finish the installer window…");
        try
        {
            using var installer = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
            if (installer != null) await installer.WaitForExitAsync();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // 1223 = the user answered "No" to the Windows permission prompt.
            throw new DriverInstallException(ex.NativeErrorCode == 1223
                ? "The installer was cancelled at the Windows permission prompt."
                : "The installer could not be started: " + ex.Message);
        }
    }

    // ---- Authenticode check (the same one Windows does before trusting a download) ----

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile, pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData, pSIPClientData;
        public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData, pwszURLReference;
        public uint dwProvFlags, dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll")]
    static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);

    static bool HasValidSignature(string path)
    {
        var fileInfo = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = path };
        IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2,        // no UI
                dwUnionChoice = 1,     // verifying a file
                pFile = pFile,
            };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");   // generic Authenticode verification
            return WinVerifyTrust(IntPtr.Zero, ref action, ref data) == 0;
        }
        finally
        {
            Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFile);
            Marshal.FreeHGlobal(pFile);
        }
    }
}

public sealed class DriverInstallException(string message) : Exception(message);

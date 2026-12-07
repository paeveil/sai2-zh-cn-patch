using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class PatchApp
{
    private const string Title = "SAI 2 简体中文补丁";
    private const string OriginalFolder = "sai2-Alpha-20261206-64bit-en";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--apply")
        {
            try
            {
                PatchData patch = LoadPatch();
                Install(patch, args[1], args[2], LoadOriginal(patch, args[1]));
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }

        Application.EnableVisualStyles();
        try
        {
            PatchData patch = LoadPatch();
            string source = ChooseSource(args);
            if (source == null)
                return 0;
            byte[] original = LoadOriginal(patch, source);

            string destination = GetDestination(source);
            string existingExe = Path.Combine(destination, "sai2.exe");
            bool alreadyPatched = File.Exists(existingExe)
                && File.Exists(Path.Combine(destination, "sai2.ini"))
                && Directory.Exists(Path.Combine(destination, "init"))
                && Hash(File.ReadAllBytes(existingExe)) == patch.patchedSha256;
            if (!alreadyPatched)
            {
                string preferredPath = destination;
                for (int suffix = 2; Directory.Exists(destination) || File.Exists(destination); suffix++)
                    destination = preferredPath + "-" + suffix;
                Install(patch, source, destination, original);
            }

            string status = alreadyPatched ? "已有校验通过的中文版。" : "已生成中文版。";
            if (MessageBox.Show(status + "\n\n" + destination + "\n\n打开文件夹？",
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Process.Start(new ProcessStartInfo(destination) { UseShellExecute = true });
            return 0;
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static string ChooseSource(string[] args)
    {
        if (args.Length == 1)
            return new DirectoryInfo(args[0]).FullName;
        if (args.Length != 0)
            throw new ArgumentException("请选择英文版目录，或使用 --apply <英文版目录> <输出目录>。");

        string nearby = AppDomain.CurrentDomain.BaseDirectory;
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", OriginalFolder);
        using (var picker = new FolderBrowserDialog())
        {
            picker.Description = "请选择已解压的 SAI 2 Alpha 2026-12-06 64 位英文版目录。";
            picker.ShowNewFolderButton = false;
            if (File.Exists(Path.Combine(nearby, "sai2.exe")))
                picker.SelectedPath = nearby;
            else if (Directory.Exists(downloads))
                picker.SelectedPath = downloads;
            return picker.ShowDialog() == DialogResult.OK ? new DirectoryInfo(picker.SelectedPath).FullName : null;
        }
    }

    private static string GetDestination(string source)
    {
        var folder = new DirectoryInfo(source);
        if (folder.Parent == null)
            throw new IOException("请选择包含 sai2.exe 的软件目录。");
        string name = Regex.Replace(folder.Name, "-en$", "", RegexOptions.IgnoreCase);
        return Path.Combine(folder.Parent.FullName, name + "-zh-CN");
    }

    private static PatchData LoadPatch()
    {
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Sai2Patch.Data"))
        {
            if (stream == null)
                throw new IOException("找不到内嵌的补丁数据。");
            using (var reader = new StreamReader(stream))
                return new JavaScriptSerializer().Deserialize<PatchData>(reader.ReadToEnd());
        }
    }

    private static byte[] LoadOriginal(PatchData patch, string source)
    {
        string executable = Path.Combine(source, "sai2.exe");
        if (!File.Exists(executable) || !File.Exists(Path.Combine(source, "sai2.ini")) ||
            !Directory.Exists(Path.Combine(source, "init")))
            throw new IOException("请选择包含 sai2.exe、sai2.ini 和 init 的英文版目录。");
        byte[] original = File.ReadAllBytes(executable);
        if (original.Length != patch.sourceSize || Hash(original) != patch.sourceSha256)
            throw new IOException("版本不匹配。此补丁适用于 SAI 2 Alpha 2026-12-06 64 位原版。");
        return original;
    }

    private static void Install(PatchData patch, string source, string destination, byte[] original)
    {
        source = new DirectoryInfo(source).FullName;
        destination = new DirectoryInfo(destination).FullName;
        string sourcePrefix = source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (destination.Equals(source, StringComparison.OrdinalIgnoreCase) ||
            destination.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase))
            throw new IOException("请选择英文版目录以外的输出目录。");
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("输出路径已存在。\n" + destination);
        string parent = Path.GetDirectoryName(destination);
        if (!Directory.Exists(parent))
            throw new DirectoryNotFoundException("输出目录的上级文件夹不存在。\n" + parent);

        byte[] patched = new byte[patch.patchedSize];
        Buffer.BlockCopy(original, 0, patched, 0, original.Length);
        int previousEnd = 0;
        foreach (object[] write in patch.writes)
        {
            int offset = (int)write[0];
            string hex = (string)write[1];
            int length = hex.Length / 2;
            if (offset < previousEnd || hex.Length % 2 != 0 || offset > patched.Length - length)
                throw new IOException("补丁数据的写入范围无效。");
            for (int i = 0; i < length; i++)
                patched[offset + i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            previousEnd = offset + length;
        }
        if (Hash(patched) != patch.patchedSha256)
            throw new IOException("生成的中文版未通过 SHA-256 校验。");

        string staging = Path.Combine(parent, ".sai2-zh-cn-" + Guid.NewGuid().ToString("N"));
        DirectoryInfo stagingFolder = Directory.CreateDirectory(staging);
        try
        {
            CopyFolder(new DirectoryInfo(Path.Combine(source, "init")), Path.Combine(staging, "init"));
            WriteIni(Path.Combine(source, "sai2.ini"), Path.Combine(staging, "sai2.ini"));
            CopyIfPresent(Path.Combine(source, "history.txt"), staging);
            foreach (string license in Directory.EnumerateFiles(source, "*.slc"))
                CopyIfPresent(license, staging);
            File.WriteAllBytes(Path.Combine(staging, "sai2.exe"), patched);
            Directory.Move(staging, destination);
        }
        catch
        {
            if (stagingFolder.Parent.FullName.Equals(parent, StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(stagingFolder.FullName))
                Directory.Delete(stagingFolder.FullName, true);
            throw;
        }
    }

    private static void CopyFolder(DirectoryInfo source, string destination)
    {
        if ((source.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("请使用完整解压后的 init 文件夹。\n" + source.FullName);
        Directory.CreateDirectory(destination);
        foreach (FileInfo file in source.EnumerateFiles())
            file.CopyTo(Path.Combine(destination, file.Name));
        foreach (DirectoryInfo child in source.EnumerateDirectories())
            CopyFolder(child, Path.Combine(destination, child.Name));
    }

    private static void CopyIfPresent(string file, string destination)
    {
        if (File.Exists(file))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
    }

    private static void WriteIni(string source, string destination)
    {
        byte[] bytes = File.ReadAllBytes(source);
        Encoding encoding = Encoding.GetEncoding(28591);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            encoding = Encoding.Unicode;
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            encoding = Encoding.BigEndianUnicode;
        string ini = encoding.GetString(bytes);
        var locale = new Regex(@"(?im)\[Locale\][^\S\r\n]*\r?$\n?(?:(?!^[ \t]*\[)[\s\S])*");
        var lang = new Regex(@"(?im)^([ \t]*lang[ \t]*=[ \t]*)[^;#\r\n]*");
        string updated = locale.IsMatch(ini)
            ? locale.Replace(ini, section => lang.IsMatch(section.Value)
                ? lang.Replace(section.Value, "${1}en", 1)
                : Regex.Replace(section.Value, @"(?i)\[Locale\]", "[Locale]\r\nlang = en"), 1)
            : ini + "\r\n[Locale]\r\nlang = en\r\n";
        File.WriteAllBytes(destination, encoding.GetBytes(updated));
    }

    private static string Hash(byte[] bytes)
    {
        using (SHA256 sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }

    public sealed class PatchData
    {
        public string sourceSha256 { get; set; }
        public int sourceSize { get; set; }
        public string patchedSha256 { get; set; }
        public int patchedSize { get; set; }
        public object[][] writes { get; set; }
    }
}

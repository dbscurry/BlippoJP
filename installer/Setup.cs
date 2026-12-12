using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("Blippo+ 日本語化MOD セットアップ")]
[assembly: AssemblyCompany("BlippoJP contributors")]
[assembly: AssemblyProduct("BlippoJP")]
[assembly: AssemblyVersion("1.0.0.0")]

internal static class Setup
{
    const string Plugin = @"BepInEx\plugins\BlippoJP";
    const string Dll = Plugin + @"\BlippoJP.dll";
    const string Dict = Plugin + @"\ja.tsv";
    const string Marker = Plugin + @"\BlippoJP-v1.install";
    const string OldLoader = "BlippoJP-1-loader";
    const string OwnLoader = "BlippoJP-2-loader";
    const string Shared = "BlippoJP-1-plugin";
    const string FirstTestDll = "F0B7D4B4B6DB529A51BA2801C7A9B819D77B7669D6B03A740D35ECA418695035";
    static readonly string[] OldDlls = {
        FirstTestDll,
        "9F01E513B17B6C787026C444FAD6D8965C117233DF803E9B0BC9C2756C4CEA1C",
        "BD64FAF747BACDBF35B589ADA3B644A2A7053B021DA3219B901863F70F7A317E",
        "B9FE8C1E0E9806CFF1A69EFF96A2F2EDCB503F30F963869F2A560A228A87F20A",
        "D8066F52028BAB1A4CF267BF6FDA138ED9E583B7E8BC466E6EBC5839B7393ABD",
        "AB84C6618A4AD6C02BCDDD0183A8CA6798300940260A51232CAFDB7F00BFC0A5"
    };
    static readonly string[] OldDictionaries = {
        "094502A5201EE04717923566C78A427C74D086C8A3B7E8EE1CB32F88280D4F81",
        "365DFF99966C03535BE109740E4A802AC62FC7C6508AE277E3F5508D3B0E04FD",
        "0C5E004AE4CE52CCFF16C81E51ACB05A85FEB97971CD786BF19F9E26B2D3663B"
    };
    // Early test builds also installed XML files with the loader.
    static readonly Dictionary<string, string> OldDocs = new Dictionary<string, string> {
        {"0Harmony.xml", "D1F02FC3ADA3A13DA307DE421225BFE56EBE24064370980979391C4BE021672F"},
        {"BepInEx.Harmony.xml", "A04FEDF08F7C81F5D01ABA6F2840A7FFCE50B79BBD24587D8DBE69AB73971D29"},
        {"BepInEx.Preloader.xml", "5CCAFFCEF1C41292D94931B24F140CA82B47A879E3439E89293285054490EB0A"},
        {"BepInEx.xml", "C0C7799BBAF1E37398F85F0BA8E02D8136C55A3165DB87063942E3FEDDA0A68C"},
        {"MonoMod.RuntimeDetour.xml", "54887808960D156550B37D602D08847607AA9E908D039F2765FB0B5E79394AA4"},
        {"MonoMod.Utils.xml", "0577B362023A3432D6E8D7934C5EDDC3E08FDBB19E191AF083E341562C5EDE38"}
    };
    static readonly string[] Directories = { "BepInEx", @"BepInEx\core", @"BepInEx\plugins", Plugin };
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static readonly Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static string game;

    static string Target(string name) { return Path.Combine(game, name); }
    static string Source(string name) { return Path.Combine(Root, "payload", name); }
    static bool IsPlugin(string name) { return name.StartsWith(Plugin + "\\", StringComparison.OrdinalIgnoreCase); }
    static void Require(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }

    static string Hash(Stream input)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
    }

    static string Digest(string path)
    {
        try { using (var stream = File.OpenRead(path)) return Hash(stream); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    static void ReadManifest()
    {
        const string name = "files.sha256";
        const string error = "配布ファイルの一覧が不正です。配布用ZIPをもう一度すべて展開してください。";
        string path = Path.Combine(Root, name);
        byte[] data = File.ReadAllBytes(path);
        using (var inner = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using (var outer = new MemoryStream(data))
            Require(inner != null && Hash(inner) == Hash(outer), error);
        // Process the exact bytes just verified against the built-in file list.
        using (var reader = new StringReader(Encoding.ASCII.GetString(data))) {
            string line;
            while ((line = reader.ReadLine()) != null) {
                Require(Regex.IsMatch(line, @"^[0-9A-F]{64}  [A-Za-z0-9._-]+(\\[A-Za-z0-9._-]+)*$"), error);
                string rel = line.Substring(66);
                Require(!rel.Split('\\').Any(p => p == "." || p == "..") && !Files.ContainsKey(rel), error);
                Files.Add(rel, line.Substring(0, 64));
            }
        }
        Require(Files.Count == 23 && Files.ContainsKey(Dll) && Files.ContainsKey(Dict), error);
    }

    static string LocateSteamGame()
    {
        string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (String.IsNullOrWhiteSpace(steam))
            steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        var paths = new List<string> { steam };
        var config = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(config)) {
            foreach (var line in File.ReadLines(config)) {
                var m = Regex.Match(line, "^\\s*\"path\"\\s*\"([^\"]+)\"");
                if (m.Success) paths.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            }
        }
        foreach (var lib in paths) {
            var dir = Path.Combine(lib, @"steamapps\common\Blippo+");
            if (File.Exists(Path.Combine(dir, "Blippo+.exe"))) return dir;
        }
        throw new InvalidOperationException("Steam版が見つかりません。Blippo+.exe のあるフォルダーを .cmd にドラッグしてください。");
    }

    static void CheckGameClosed()
    {
        foreach (var process in Process.GetProcessesByName("Blippo+")) {
            using (process) {
                try {
                    if (!String.Equals(process.MainModule.FileName, Target("Blippo+.exe"), StringComparison.OrdinalIgnoreCase))
                        continue;
                } catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { if (process.HasExited) continue; }
                throw new InvalidOperationException("先に Blippo+ を終了してください。");
            }
        }
    }

    static void CheckPath(string path, bool directory)
    {
        FileAttributes flags;
        try { flags = File.GetAttributes(path); }
        catch (FileNotFoundException) { return; }
        catch (DirectoryNotFoundException) { return; }
        Require((flags & FileAttributes.ReparsePoint) == 0, "リンクが存在するため中止します。 " + path);
        Require(((flags & FileAttributes.Directory) != 0) == directory, "同じ名前の既存ファイルまたはフォルダーがあります。 " + path);
    }

    // An inaccessible folder or a link may belong to another plugin.
    static bool OtherModules()
    {
        var dirs = new Stack<string>();
        try {
            foreach (string name in new[] { "plugins", "patchers", "core" }) {
                var path = Target(@"BepInEx\" + name);
                CheckPath(path, true);
                if (Directory.Exists(path)) dirs.Push(path);
            }
            while (dirs.Count != 0) {
                foreach (var path in Directory.EnumerateFileSystemEntries(dirs.Pop())) {
                    FileAttributes flags = File.GetAttributes(path);
                    if ((flags & FileAttributes.ReparsePoint) != 0) return true;
                    if ((flags & FileAttributes.Directory) != 0) dirs.Push(path);
                    else if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                             !Files.ContainsKey(path.Substring(game.Length + 1))) return true;
                }
            }
            return false;
        } catch (Exception) { return true; }
    }

    // A null previous hash means creation. A null next hash means removal.
    sealed class Change
    {
        public readonly string Name, Previous, Next;
        public string Stage, Backup;
        public bool Applied;
        public Change(string name, string previous, string next)
        {
            Name = name; Previous = previous; Next = next;
        }
    }

    static void CleanTemporary(string path)
    {
        if (path == null) return;
        try { File.Delete(path); }
        catch (Exception) { Console.WriteLine("一時ファイルを残しました。 " + path); }
    }

    static void Commit(List<Change> changes, byte[] marker)
    {
        // Stage on the destination volume. Keep backups until the entire plan succeeds.
        CheckGameClosed();
        try {
            foreach (var edit in changes) {
                string path = Target(edit.Name);
                string temp = path + "." + Guid.NewGuid().ToString("N");
                if (edit.Previous != null) edit.Backup = temp + ".previous";
                if (edit.Next == null) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                edit.Stage = temp;
                if (edit.Name == Marker) {
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                        output.Write(marker, 0, marker.Length);
                } else {
                    File.Copy(Source(edit.Name), temp, false);
                }
                Require(Digest(temp) == edit.Next, "書き込みに失敗しました。 " + edit.Name);
            }
            foreach (var edit in changes) {
                string path = Target(edit.Name);
                CheckPath(path, false);
                Require(Digest(path) == edit.Previous, "処理中にファイルが変わりました。 " + edit.Name);
                if (edit.Next == null) File.Move(path, edit.Backup);
                else if (edit.Previous == null) File.Move(edit.Stage, path);
                else File.Replace(edit.Stage, path, edit.Backup);
                edit.Applied = true;
                Require(Digest(path) == edit.Next && (edit.Backup == null || Digest(edit.Backup) == edit.Previous),
                        "書き込みを確認できませんでした。 " + edit.Name);
            }
        } catch {
            foreach (var edit in changes.AsEnumerable().Reverse()) {
                if (!edit.Applied) continue;
                string path = Target(edit.Name);
                try {
                    Require(Digest(path) == edit.Next, "変更を検出しました。");
                    if (edit.Backup == null) File.Delete(path);
                    else if (edit.Next == null) File.Move(edit.Backup, path);
                    else File.Replace(edit.Backup, path, null);
                } catch (Exception) {
                    Console.WriteLine("復元できませんでした。ファイルを確認してください。 " + (edit.Backup ?? path));
                }
            }
            throw;
        } finally {
            foreach (var edit in changes) CleanTemporary(edit.Stage);
        }
        foreach (var edit in changes) CleanTemporary(edit.Backup);
    }

    static void Install(string mode, bool check)
    {
        bool owned = mode != null;
        bool loader = owned ? mode != Shared : !Files.Keys.Any(n => !IsPlugin(n) && File.Exists(Target(n)));
        if (!owned && loader)
            Require(!OtherModules(), "既存の拡張機能が見つかりました。ローダーを追加せずに終了します。");
        if (!owned)
            Require(!Files.Keys.Any(n => IsPlugin(n) && File.Exists(Target(n))),
                    "既存の日本語化MODが見つかりました。導入元を確認してください。");

        foreach (string dir in Directories) CheckPath(Source(dir), true);
        var plan = new List<Change>();
        foreach (var pair in Files) {
            string name = pair.Key;
            CheckPath(Source(name), false);
            Require(Digest(Source(name)) == pair.Value, "配布ファイルが不足または破損しています。 " + name);
            string existing = Digest(Target(name));
            if (existing == pair.Value) continue;
            if (existing == null) {
                Require(loader || IsPlugin(name), "既存のBepInEx構成が異なります。 " + name);
            } else if (owned && name == Dict) {
                if (!OldDictionaries.Contains(existing)) {
                    Console.WriteLine("編集済みの ja.tsv を保持します。");
                    continue;
                }
            } else {
                Require(owned && name == Dll && OldDlls.Contains(existing),
                        "異なる既存ファイルがあるため変更しません。 " + name);
            }
            plan.Add(new Change(name, existing, pair.Value));
        }
        if (check) {
            Console.WriteLine("整合性を確認しました。追加・更新予定は {0} ファイルです。", plan.Count);
            return;
        }
        if (plan.Count == 0) {
            Console.WriteLine("日本語化MODは導入済みです。");
            return;
        }
        // Commit the plugin after its data files, then record loader ownership.
        plan = plan.OrderBy(c => c.Name == Dll).ToList();
        byte[] marker = null;
        if (!owned) {
            marker = Encoding.ASCII.GetBytes((loader ? OwnLoader : Shared) + "\r\n");
            using (var stream = new MemoryStream(marker))
                plan.Add(new Change(Marker, null, Hash(stream)));
        }
        Commit(plan, marker);
        Console.WriteLine(owned ? "日本語化MODを更新しました。" : "日本語化MODを導入しました。");
        Console.WriteLine("Steamから起動し、「設定」→「字幕」→「オン」で字幕を表示できます。");
    }

    static void Remove(string mode)
    {
        if (mode == null) {
            Console.WriteLine("このセットアップで導入したMODはありません。");
            return;
        }
        string installed = Digest(Target(Dll));
        Require(installed == null || installed == Files[Dll] || OldDlls.Contains(installed),
                "別の版のDLLです。対応する版で解除してください。");
        var targets = Files.Where(p => IsPlugin(p.Key)).ToDictionary(p => p.Key, p => p.Value);
        if (installed == FirstTestDll) {
            // The earliest test build had no fonts. Never claim someone else's copies.
            targets.Clear();
            targets.Add(Dict, Files[Dict]);
        }
        targets[Dll] = installed;
        string dict = Digest(Target(Dict));
        if (OldDictionaries.Contains(dict)) targets[Dict] = dict;
        if (mode != Shared) {
            var loader = Files.Where(p => !IsPlugin(p.Key)).ToList();
            if (OtherModules() || loader.Any(p => File.Exists(Target(p.Key)) && Digest(Target(p.Key)) != p.Value)) {
                Console.WriteLine("他のMODまたは変更を検出したため、BepInExを残します。");
            } else {
                foreach (var entry in loader) targets.Add(entry.Key, entry.Value);
                if (mode == OldLoader)
                    foreach (var entry in OldDocs) targets.Add(@"BepInEx\core\" + entry.Key, entry.Value);
            }
        }
        var plan = new List<Change>();
        foreach (var file in targets.OrderByDescending(p => p.Key == Dll)) {
            CheckPath(Target(file.Key), false);
            string digest = Digest(Target(file.Key));
            if (digest == null) continue;
            if (digest == file.Value) plan.Add(new Change(file.Key, digest, null));
            else {
                Require(file.Key != Dll, "DLLが更新されたため中止します。");
                Console.WriteLine("変更されたファイルを残します。 " + file.Key);
            }
        }
        string marker = Digest(Target(Marker));
        Require(marker != null && File.ReadAllText(Target(Marker)).Trim() == mode, "導入記録が変わりました。");
        plan.Add(new Change(Marker, marker, null));
        Commit(plan, null);
        foreach (var dir in Directories.Reverse()) {
            string path = Target(dir);
            try {
                if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
                    Directory.Delete(path, false);
            } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        Console.WriteLine("日本語化MODを解除しました。");
    }

    static void Run(string action)
    {
        Console.WriteLine("Blippo+ 日本語化MOD  " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
        Console.WriteLine(game);
        Require(File.Exists(Target("Blippo+.exe")), "Blippo+.exe のあるフォルダーを指定してください。");
        CheckGameClosed();
        if (action != "Remove") {
            const string managed = @"Blippo+_Data\Managed\";
            Require(Digest(Target(managed + "Assembly-CSharp.dll")) ==
                        "7E909A76FDA384CADB9023BCEB9D1E384B12D55B5E940C98E42DF63EC91BE897" &&
                    Digest(Target(managed + "NobleRobot.Local.dll")) ==
                        "A4585ADF24B56D7C8986ABFB22111799DE86577A900D0A004ABF790A603F5E67",
                    "未対応のゲーム版です。このMODはSteamビルド 24136980 用です。");
        }
        ReadManifest();
        foreach (var dir in Directories) CheckPath(Target(dir), true);
        foreach (var name in Files.Keys) CheckPath(Target(name), false);
        CheckPath(Target(Marker), false);
        string mode = File.Exists(Target(Marker)) ? File.ReadAllText(Target(Marker)).Trim() : null;
        Require(mode == null || mode == OldLoader || mode == OwnLoader || mode == Shared,
                "既存の導入記録を確認できません。ファイルは変更しません。");
        if (action == "Remove") Remove(mode);
        else Install(mode, action == "Check");
    }

    static int Main(string[] args)
    {
        try {
            Console.OutputEncoding = new UTF8Encoding(false);
            Require((args.Length == 1 || (args.Length == 3 && args[1] == "-GamePath")) &&
                    (args[0] == "Check" || args[0] == "Install" || args[0] == "Remove"),
                    "展開先の Install.cmd または Remove.cmd を実行してください。");
            string dir = args.Length == 1 ? LocateSteamGame() : args[2];
            Require(!String.IsNullOrWhiteSpace(dir), "ゲームフォルダーが指定されていません。");
            game = Path.GetFullPath(dir).TrimEnd('\\', '/');
            if (File.Exists(game) && Path.GetFileName(game).Equals("Blippo+.exe", StringComparison.OrdinalIgnoreCase))
                game = Path.GetDirectoryName(game);
            bool created;
            using (var guard = new Mutex(true, @"Local\BlippoJP_Setup", out created)) {
                Require(created, "別のセットアップが実行中です。完了をお待ちください。");
                try { Run(args[0]); }
                finally { guard.ReleaseMutex(); }
            }
            return 0;
        } catch (PathTooLongException) {
            Console.Error.WriteLine("パスが長すぎます。ZIPを浅い階層のフォルダーに展開してください。");
        } catch (UnauthorizedAccessException) {
            Console.Error.WriteLine("ファイルを開けません。ゲームを終了し、フォルダーへのアクセス権を確認してください。");
        } catch (FileNotFoundException e) {
            Console.Error.WriteLine("ファイルが見つかりません。ZIPをすべて展開してください。 " + e.FileName);
        } catch (Exception e) {
            Console.Error.WriteLine(e.Message);
        }
        return 1;
    }
}

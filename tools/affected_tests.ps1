<#
.SYNOPSIS
  Which tests does a change need? Prints core tests, tour keys, multiplayer keys and the ready command line (0.49).

.DESCRIPTION
  Compares -Base with HEAD (or with the working tree, -WorkTree) and maps every changed file to test keys:
  1. Step files (src/Tour, the step lists in Main.cs, tools/mp_test.ps1): the changed method is followed to the steps that
     call it, so a changed step gives its own key and a changed helper gives the keys of all steps that use it.
  2. Feature code and data: tools/test_map.json (file patterns -> keys, kept by hand).
  3. Names: a changed method, field or data id that only a few steps mention adds the keys of these steps.
  Safe side: a changed code file without any key is named "unbekannt"; broad core files and helpers used by many steps
  say "Volltest empfohlen" with the reason. Changed lines that are only comments or blank count as nothing in .cs files.
  Nothing is built or started.

.PARAMETER Base      Commit, branch or tag to compare with (default: the last tag before HEAD).
.PARAMETER Head      Look at this commit instead of the checked out one (e.g. -Base abc~1 -Head abc for one old commit).
.PARAMETER WorkTree  Count uncommitted and new files, too.
.PARAMETER Json      Result as JSON for scripts.
.PARAMETER Check     Only check the map: every tour and multiplayer key of the code is in test_map.json and every key there
                     exists. Exit code 1 if not. Also lists files in src/ and data/ without an entry (no error).
.PARAMETER Files     Also print the keys and the reason per changed file.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\affected_tests.ps1 -Base HEAD~1 -Files
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\affected_tests.ps1 -WorkTree -Base HEAD
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\affected_tests.ps1 -Check
#>
param(
    [string]$Base = '',
    [string]$Head = '',
    [switch]$WorkTree,
    [switch]$Json,
    [switch]$Check,
    [switch]$Files
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
$Project = Split-Path -Parent $PSScriptRoot
$MaxNameKeys = 8      # a name used by more steps than this says nothing about a feature
$MaxHelperKeys = 25   # a step helper used by more steps than this belongs to the test frame
$MaxShare = 0.4       # more than this share of all keys: a focused run is not worth it

# Text work in C#: hundreds of files, PowerShell loops would take a minute.
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

public class AtMember { public string File; public string Name; public int From; public int To; public HashSet<string> Words = new HashSet<string>(); }

public class AtChange { public string Path; public List<int> Lines = new List<int>(); public List<string> Text = new List<string>(); public List<int> TextLine = new List<int>(); }

public static class AffectedScan
{
    static readonly Regex Word = new Regex("[A-Za-z_][A-Za-z0-9_]*(?:\\.[a-z][a-z0-9_]*)*", RegexOptions.Compiled);
    static readonly Regex Ident = new Regex("[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled);
    static readonly Regex Literal = new Regex("\"([a-z][a-z0-9_.]*)\"", RegexOptions.Compiled);
    static readonly Regex TypeDecl = new Regex("\\b(?:class|struct|interface|enum|record)\\s+(?:struct\\s+|class\\s+)?(\\w+)", RegexOptions.Compiled);
    static readonly Regex Decl = new Regex("(\\w+)(?:<[\\w, ]+>)?\\(|(\\w+)\\s*(?:=>|=|;|\\{|$)", RegexOptions.Compiled);

    public static string Git(string dir, string args)
    {
        var info = new ProcessStartInfo("git", "-c core.quotepath=off " + args);
        info.WorkingDirectory = dir; info.UseShellExecute = false; info.CreateNoWindow = true;
        info.RedirectStandardOutput = true; info.RedirectStandardError = true;
        info.StandardOutputEncoding = Encoding.UTF8;
        using (var p = Process.Start(info))
        {
            var err = p.StandardError.ReadToEndAsync();
            string text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) throw new Exception("git " + args + ": " + err.Result.Trim());
            return text;
        }
    }

    // Members of the types in a file with a file-scoped namespace: declarations indented by four spaces.
    public static List<AtMember> Members(string file, string text)
    {
        var list = new List<AtMember>();
        string[] lines = text.Split('\n');
        AtMember cur = null; bool open = false; string type = null;
        for (int i = 0; i < lines.Length; i++)
        {
            string s = lines[i].TrimEnd('\r');
            if (s.Length > 0 && (char.IsLetter(s[0]) || s[0] == '['))
            {
                Match top = TypeDecl.Match(s);
                if (top.Success && !s.StartsWith("using")) { type = top.Groups[1].Value; cur = null; open = false; list.Add(new AtMember { File = file, Name = type, From = i + 1, To = i + 1 }); }
            }
            if (s.Length > 4 && s.StartsWith("    ") && s[4] != ' ')
            {
                char c = s[4];
                if (c == '}' || c == '{' || c == ')') { if (cur != null) { cur.To = i + 1; Add(cur, s); } if (c == '}') open = false; continue; }
                if (c == '/' || c == '[' || c == '#')
                {
                    // Comment, attribute: belongs to the declaration below.
                    if (!open) { open = true; cur = new AtMember { File = file, Name = "", From = i + 1, To = i + 1 }; list.Add(cur); }
                    if (c != '[' || !Regex.IsMatch(s, "\\]\\s*\\w")) continue;
                }
                string name = NameOf(s);
                if (name.Length > 0)
                {
                    if (!(open && cur != null && cur.Name.Length == 0)) { cur = new AtMember { File = file, From = i + 1 }; list.Add(cur); }
                    cur.Name = name; cur.To = i + 1; open = false;
                }
            }
            if (cur != null && s.Trim().Length > 0) { cur.To = i + 1; Add(cur, s); }
        }
        return list;
    }

    static string NameOf(string line)
    {
        int c = line.IndexOf("//"); if (c > 0) line = line.Substring(0, c);
        Match t = TypeDecl.Match(line);
        if (t.Success && line.IndexOf('(') < 0 || t.Success && line.Contains("record")) return t.Groups[1].Value;
        Match m = Decl.Match(line.TrimEnd());
        if (!m.Success) return "";
        return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
    }

    static void Add(AtMember m, string line)
    {
        string t = line.TrimStart();
        if (t.StartsWith("//")) return;
        int c = t.IndexOf(" // "); if (c > 0) t = t.Substring(0, c);
        foreach (Match w in Ident.Matches(t)) m.Words.Add(w.Value);
        foreach (Match w in Literal.Matches(t)) m.Words.Add("\"" + w.Groups[1].Value + "\"");
    }

    // git diff -U0: per file the changed lines (numbers in the new file; a deletion counts at the line before it).
    public static List<AtChange> Diff(string text)
    {
        var list = new List<AtChange>(); AtChange cur = null; int line = 0; bool body = false; string old = null;
        foreach (string raw in text.Split('\n'))
        {
            string s = raw.TrimEnd('\r');
            if (s.StartsWith("diff --git ")) { cur = null; body = false; continue; }
            if (!body && s.StartsWith("--- ")) { old = s.Substring(4).TrimEnd('\t'); continue; }
            if (!body && s.StartsWith("+++ "))
            {
                string p = s.Substring(4).TrimEnd('\t'); if (p == "/dev/null") p = old;
                cur = new AtChange { Path = p.Substring(2) }; list.Add(cur); continue;
            }
            if (s.StartsWith("@@ ") && cur != null)
            {
                Match m = Regex.Match(s, "\\+(\\d+)"); line = int.Parse(m.Groups[1].Value); body = true; continue;
            }
            if (!body || cur == null || s.Length == 0) continue;
            if (s[0] == '+') { cur.Lines.Add(line); cur.Text.Add(s.Substring(1)); cur.TextLine.Add(line); line++; }
            else if (s[0] == '-') { cur.Lines.Add(line); cur.Text.Add(s.Substring(1)); cur.TextLine.Add(line); }
        }
        return list;
    }

    public static bool IsComment(string line) { string t = line.Trim(); return t.Length == 0 || t.StartsWith("//"); }

    // Lines that say something: without comments and blank lines.
    public static AtChange CodeOnly(AtChange c)
    {
        var r = new AtChange { Path = c.Path };
        for (int i = 0; i < c.Text.Count; i++) if (!IsComment(c.Text[i])) { r.Lines.Add(c.TextLine[i]); r.Text.Add(c.Text[i]); r.TextLine.Add(c.TextLine[i]); }
        return r;
    }

    public static List<AtMember> Touched(List<AtMember> members, AtChange c)
    {
        var r = new List<AtMember>();
        int[] lines = c.Lines.ToArray(); Array.Sort(lines);
        foreach (var m in members)
        {
            int i = Array.BinarySearch(lines, m.From); if (i < 0) i = ~i;
            if (i < lines.Length && lines[i] <= m.To) r.Add(m);
        }
        return r;
    }

    public static List<string> Names(List<AtMember> members)
    {
        var seen = new HashSet<string>(); var r = new List<string>();
        foreach (var m in members) if (m.Name.Length > 0 && seen.Add(m.Name)) r.Add(m.Name);
        return r;
    }

    // Changed names that only a few steps mention (and that are not declared all over the code); their keys go to keys.
    public static List<string> Hits(List<string> names, Dictionary<string, HashSet<string>> mentions, Dictionary<string, int> declared, int max, HashSet<string> keys)
    {
        var r = new List<string>();
        foreach (string n in names)
        {
            HashSet<string> k; int c;
            if (n.Length < 4 || !mentions.TryGetValue(n, out k) || k.Count > max) continue;
            if (declared.TryGetValue(n, out c) && c > 2) continue;
            keys.UnionWith(k); r.Add(n);
        }
        return r;
    }

    // Step members: name -> all members of that name; root method -> everything it reaches.
    public static Dictionary<string, HashSet<string>> Owners(List<AtMember> members, Dictionary<string, List<string>> roots)
    {
        var words = new Dictionary<string, HashSet<string>>();
        foreach (var m in members)
        {
            if (m.Name.Length == 0) continue;
            HashSet<string> w; if (!words.TryGetValue(m.Name, out w)) words[m.Name] = w = new HashSet<string>();
            w.UnionWith(m.Words);
        }
        var owners = new Dictionary<string, HashSet<string>>();
        foreach (var root in roots)
        {
            var seen = new HashSet<string>(); var todo = new Stack<string>();
            foreach (string start in root.Value) if (words.ContainsKey(start) && seen.Add(start)) todo.Push(start);
            while (todo.Count > 0)
                foreach (string w in words[todo.Pop()]) if (words.ContainsKey(w) && seen.Add(w)) todo.Push(w);
            foreach (string name in seen)
            {
                HashSet<string> o; if (!owners.TryGetValue(name, out o)) owners[name] = o = new HashSet<string>();
                o.Add(root.Key);
            }
        }
        return owners;
    }

    // Word (or "id") -> keys of the steps that mention it.
    public static Dictionary<string, HashSet<string>> Mentions(List<AtMember> members, Dictionary<string, HashSet<string>> owners)
    {
        var r = new Dictionary<string, HashSet<string>>();
        foreach (var m in members)
        {
            HashSet<string> o; if (m.Name.Length == 0 || !owners.TryGetValue(m.Name, out o)) continue;
            foreach (string w in m.Words)
            {
                HashSet<string> k; if (!r.TryGetValue(w, out k)) r[w] = k = new HashSet<string>();
                k.UnionWith(o);
            }
        }
        return r;
    }

    // In how many files a member name is declared (Update, Count ... say nothing).
    public static Dictionary<string, int> Declared(string[] files)
    {
        var r = new Dictionary<string, int>();
        foreach (string f in files)
        {
            var names = new HashSet<string>();
            foreach (string raw in File.ReadAllLines(f))
                if (raw.Length > 4 && raw.StartsWith("    ") && (char.IsLetter(raw[4]) || raw[4] == '_')) { string n = NameOf(raw); if (n.Length > 0) names.Add(n); }
            foreach (string n in names) { int c; r.TryGetValue(n, out c); r[n] = c + 1; }
        }
        return r;
    }
}
'@

function Split-Keys([string]$s) { return @($s -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
function ConvertTo-Pattern([string]$glob) { return '^' + [regex]::Escape($glob).Replace('\*', '.*').Replace('\?', '.') + '$' }
function New-Set { return , (New-Object 'System.Collections.Generic.HashSet[string]') }

# ---------------------------------------------------------------- the version to look at

$git = { param($a) [AffectedScan]::Git($Project, $a) }
$Prefix = (& $git 'rev-parse --show-prefix').Trim()
if ($Prefix) { throw "$Project is not the top folder of its repository" }
if ($Head -and $WorkTree) { throw '-Head and -WorkTree exclude each other' }
$headRef = if ($Head) { $Head } else { 'HEAD' }
if (-not $Base) { $Base = (& $git "describe --tags --abbrev=0 $headRef").Trim() }
$Root = $Project; $tempRoot = ''
if ($Head) {
    # An old commit: its sources in a temporary folder, so that line numbers and steps fit.
    $tempRoot = Join-Path ([IO.Path]::GetTempPath()) ('gw_affected_' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory $tempRoot | Out-Null
    $zip = Join-Path $tempRoot 'src.zip'
    [void](& $git "archive --format=zip -0 -o `"$zip`" $Head src tools/mp_test.ps1 data")
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $Root = Join-Path $tempRoot 'tree'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $Root)
}
try {

$map = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'test_map.json')) | ConvertFrom-Json

# ---------------------------------------------------------------- keys and their steps

$mainText = [IO.File]::ReadAllText((Join-Path $Root 'src\Main\Main.cs'))
$i0 = $mainText.IndexOf('TourSteps() => new()')
if ($i0 -lt 0) { throw 'TourSteps() not found in src/Main/Main.cs' }
$i1 = $mainText.IndexOf('};', $i0)
$roots = New-Object 'System.Collections.Generic.Dictionary[string,System.Collections.Generic.List[string]]'
function Add-Root([string]$key, [string]$method) {
    if (-not $roots.ContainsKey($key)) { $roots[$key] = New-Object 'System.Collections.Generic.List[string]' }
    if (-not $roots[$key].Contains($method)) { $roots[$key].Add($method) }
}
$tourKeys = @()
foreach ($m in [regex]::Matches($mainText.Substring($i0, $i1 - $i0), '\("([a-z0-9]+)",\s*(Tour\w+)')) {
    $tourKeys += $m.Groups[1].Value; Add-Root ('t:' + $m.Groups[1].Value) $m.Groups[2].Value
}

$mpText = [IO.File]::ReadAllText((Join-Path $Root 'tools\mp_test.ps1'))
$mpLines = $mpText -split "`r?`n"
$gk = [regex]::Match($mpText, '\$script:GroupKeys = @\{(.*?)\}\r?\n', 'Singleline').Groups[1].Value
$groupKeys = @{ }
foreach ($m in [regex]::Matches($gk, "'([a-z0-9_+]+)'\s*=\s*@\(([^)]*)\)")) {
    $groupKeys[$m.Groups[1].Value] = @([regex]::Matches($m.Groups[2].Value, "'([a-z0-9_]+)'") | ForEach-Object { $_.Groups[1].Value })
}
$mpKeys = @($groupKeys.Values | ForEach-Object { $_ } | Select-Object -Unique | Sort-Object)
if ($tourKeys.Count -lt 10 -or $mpKeys.Count -lt 10) { throw 'could not read the keys from Main.cs / mp_test.ps1' }

# Multiplayer steps: MpRuns("key") ... await MpX(), or role is "x" ... await MpX() with the role in the key's own part of mp_test.ps1.
$roleMethod = @{ }
foreach ($line in ($mainText -split "`n")) {
    $call = [regex]::Match($line, '\b(Mp[A-Z]\w+)\((?!")')
    foreach ($m in [regex]::Matches($line, 'MpRuns\("([a-z0-9_]+)"\)\)\s*(?:await\s+)?(Mp\w+)\(')) { Add-Root ('m:' + $m.Groups[1].Value) $m.Groups[2].Value }
    if ($line -match '^\s*if \(\(?role (is|==) "' -and $line -notmatch 'MpRuns' -and $line -match 'await (Mp\w+)\(') {
        $method = $Matches[1]
        foreach ($m in [regex]::Matches($line.Substring(0, $line.IndexOf('await')), '"([a-z0-9]+)"')) { $roleMethod[$m.Groups[1].Value] = $method }
    }
}
# Parts of mp_test.ps1: line number -> keys (functions Test-X, blocks "if (... -contains 'key')").
$mpParts = New-Object System.Collections.Generic.List[object]
$mpFuncKeys = @{ }
for ($i = 150; $i -lt $mpLines.Count; $i++) {
    $line = $mpLines[$i]; $keys = @(); $kind = ''
    if ($line -match '^function (Test-\w+)') { $kind = $Matches[1] }
    elseif ($line -match '^if \(\$script:OnlyKeys\.Count -eq 0') {
        $kind = 'block'
        $keys = @([regex]::Matches($line, "-contains '([a-z0-9_]+)'") | ForEach-Object { $_.Groups[1].Value })
        if ($keys.Count -eq 0 -and $line -match '\((\$\w+) \| Where-Object') {
            $def = [regex]::Match($mpText, [regex]::Escape($Matches[1]) + ' = @\(([^)]*)\)').Groups[1].Value
            $keys = @([regex]::Matches($def, "'([a-z0-9_]+)'") | ForEach-Object { $_.Groups[1].Value })
        }
    }
    elseif ($line -match '^foreach \(\$\w+ in ') {
        # One loop for several keys: foreach ($pg in @(@('pings42', ...), @('cavegate42', ...)))
        $keys = @([regex]::Matches($line, "'([a-z0-9_]+)'") | ForEach-Object { $_.Groups[1].Value } | Where-Object { $mpKeys -contains $_ })
        if ($keys.Count) { $kind = 'block' }
    }
    if (-not $kind) { continue }
    $end = $i; if ($line -notmatch '\}\s*$') { while ($end -lt $mpLines.Count - 1 -and $mpLines[$end] -notmatch '^\}') { $end++ } }
    $partText = $mpLines[$i..$end] -join "`n"
    if ($kind -eq 'block') {
        foreach ($m in [regex]::Matches($partText, "\b[a-z0-9]{2,6}\b")) { if ($roleMethod.ContainsKey($m.Value)) { foreach ($k in $keys) { Add-Root ('m:' + $k) $roleMethod[$m.Value] } } }
    } else {
        $keys = @([regex]::Matches($partText, "Add-Result '([a-z0-9_+]+)'") | ForEach-Object { $groupKeys[$_.Groups[1].Value] } | Where-Object { $_ } | Select-Object -Unique)
        $mpFuncKeys[$kind] = $keys
    }
    $mpParts.Add([pscustomobject]@{ From = $i + 1; To = $end + 1; Keys = $keys })
    $i = $end
}
foreach ($p in $map.mpSteps.PSObject.Properties) { foreach ($x in (Split-Keys $p.Value)) { Add-Root ('m:' + $p.Name) $x } }

# ---------------------------------------------------------------- the map

function Join-Patterns($globs) { if (@($globs).Count) { return [regex]::new((@($globs | ForEach-Object { ConvertTo-Pattern $_ }) -join '|'), 'IgnoreCase') } return $null }
$rules = @($map.features | ForEach-Object {
    [pscustomobject]@{ Name = $_.name; Tour = Split-Keys $_.tour; Mp = Split-Keys $_.mp
        ByName = Join-Patterns @($_.files | Where-Object { -not ($_.Contains('/') -or $_ -like '*.txt') })
        ByPath = Join-Patterns @($_.files | Where-Object { $_.Contains('/') -or $_ -like '*.txt' }) } })
$nothing = Join-Patterns $map.nothing; $coreFiles = Join-Patterns $map.core
$fullRules = @($map.full | ForEach-Object { [pscustomobject]@{ Regex = Join-Patterns $_.files; Why = $_.why } })
$manualRules = @($map.manual | ForEach-Object { [pscustomobject]@{ Regex = Join-Patterns $_.files; Hint = $_.hint } })
function Get-Rules([string]$path) {
    $name = $path.Substring($path.LastIndexOf('/') + 1); $code = $path.StartsWith('src/') -and -not $path.StartsWith('src/Tour/')
    foreach ($r in $rules) {
        if (($r.ByPath -and $r.ByPath.IsMatch($path)) -or ($code -and $r.ByName -and $r.ByName.IsMatch($name))) { $r }
    }
}

$mapErrors = @()
if (-not $Head) {
    $mapTour = @($rules | ForEach-Object { $_.Tour } | Select-Object -Unique); $mapMp = @($rules | ForEach-Object { $_.Mp } | Select-Object -Unique)
    foreach ($k in $tourKeys) { if ($mapTour -notcontains $k) { $mapErrors += "Rundgang-Schlüssel '$k' fehlt in test_map.json" } }
    foreach ($k in $mpKeys) {
        if ($mapMp -notcontains $k) { $mapErrors += "Mehrspieler-Schlüssel '$k' fehlt in test_map.json" }
        if (-not $roots.ContainsKey('m:' + $k)) { $mapErrors += "Mehrspieler-Schlüssel '$k': Schritt-Methode nicht gefunden (mpSteps in test_map.json)" }
    }
    foreach ($r in $rules) {
        foreach ($k in $r.Tour) { if ($k -ne 'intro' -and $tourKeys -notcontains $k) { $mapErrors += "test_map.json, '$($r.Name)': Rundgang-Schlüssel '$k' gibt es nicht" } }
        foreach ($k in $r.Mp) { if ($mpKeys -notcontains $k) { $mapErrors += "test_map.json, '$($r.Name)': Mehrspieler-Schlüssel '$k' gibt es nicht" } }
    }
}
if ($Check) {
    $all = @((& $git 'ls-files --cached --others --exclude-standard -- src data') -split "`n" | Where-Object { $_ -and $_ -notmatch '\.(uid|import)$' })
    $open = @()
    foreach ($f in $all) {
        if ($f.StartsWith('src/Tour/') -or $nothing.IsMatch($f) -or @(Get-Rules $f).Count) { continue }
        if (-not @($fullRules + $manualRules | Where-Object { $_.Regex.IsMatch($f) }).Count) { $open += $f }
    }
    $dead = @()
    $names = @($all | Where-Object { -not $_.StartsWith('src/Tour/') -and $_.StartsWith('src/') } | ForEach-Object { $_.Substring($_.LastIndexOf('/') + 1) })
    foreach ($f in $map.features) { foreach ($g in $f.files) { if (-not $g.Contains('/') -and $g -notlike '*.txt') { $rx = ConvertTo-Pattern $g; if (-not @($names -match $rx).Count) { $dead += "$($f.name): $g" } } } }
    if ($Json) { [pscustomobject]@{ ok = ($mapErrors.Count -eq 0); errors = $mapErrors; filesWithoutEntry = $open; patternsWithoutFile = $dead } | ConvertTo-Json -Depth 4 }
    else {
        if ($mapErrors.Count) { $mapErrors | ForEach-Object { "FEHLER $_" } } else { "test_map.json: OK ($($tourKeys.Count) Rundgang-, $($mpKeys.Count) Mehrspieler-Schlüssel, $($rules.Count) Bereiche)" }
        if ($open.Count) { "Dateien ohne Eintrag ($($open.Count)): $($open -join ', ')" }
        if ($dead.Count) { "Muster ohne Datei ($($dead.Count)): $($dead -join '; ')" }
    }
    exit $(if ($mapErrors.Count) { 1 } else { 0 })
}

# ---------------------------------------------------------------- what changed

$range = if ($WorkTree) { "`"$Base`"" } else { "`"$Base`" `"$headRef`"" }
$paths = New-Object System.Collections.Generic.List[string]
foreach ($l in ((& $git "diff --name-only --no-renames $range") -split "`n")) { if ($l) { $paths.Add($l) } }
$untracked = @(); if ($WorkTree) { $untracked = @((& $git 'ls-files --others --exclude-standard') -split "`n" | Where-Object { $_ }); foreach ($l in $untracked) { $paths.Add($l) } }
$changes = @{ }
foreach ($c in [AffectedScan]::Diff((& $git "diff -U0 --no-color --no-ext-diff --no-renames $range -- src data tools/mp_test.ps1"))) { $changes[$c.Path] = $c }
foreach ($l in $untracked) {
    if ($l -notmatch '^(src|data)/.*\.(cs|json)$') { continue }
    $c = New-Object AtChange; $c.Path = $l; $n = 0
    foreach ($t in [IO.File]::ReadAllLines((Join-Path $Root $l))) { $n++; $c.Lines.Add($n); $c.Text.Add($t); $c.TextLine.Add($n) }
    $changes[$l] = $c
}
$warnings = @($mapErrors)
if (-not $WorkTree -and -not $Head) {
    $dirty = @((& $git 'status --porcelain -- src data tools shaders') -split "`n" | Where-Object { $_ -and $_ -notmatch '\.(uid|import)$' })
    if ($dirty.Count) { $warnings += "$($dirty.Count) nicht committete Datei(en) nicht mitgezählt (-WorkTree)" }
}

# Steps: members of src/Tour and the Tour*/Mp* methods of Main.cs, and which keys reach them.
$stepMembers = New-Object 'System.Collections.Generic.List[AtMember]'; $membersOf = @{ }
foreach ($f in [IO.Directory]::GetFiles((Join-Path $Root 'src\Tour'), '*.cs')) {
    $n = [IO.Path]::GetFileName($f)
    if ($n -match '^(Bench|IconSheet|ModelSheet|SkinSheet|ReadmePictures)') { continue }
    $membersOf["src/Tour/$n"] = [AffectedScan]::Members("src/Tour/$n", [IO.File]::ReadAllText($f))
    $stepMembers.AddRange($membersOf["src/Tour/$n"])
}
$mainMembers = [AffectedScan]::Members('src/Main/Main.cs', $mainText)
foreach ($m in $mainMembers) { if ($m.Name -cmatch '^(Tour|Mp)[A-Z]' -and $m.Name -notin 'TourSteps', 'TourOnly', 'MpTest', 'MpRuns') { $stepMembers.Add($m) } }
$owners = [AffectedScan]::Owners($stepMembers, $roots)
$mentions = [AffectedScan]::Mentions($stepMembers, $owners)
$declared = $null

$tourLine0 = ($mainText.Substring(0, $i0) -split "`n").Count
$tourLine1 = ($mainText.Substring(0, $i1) -split "`n").Count

$rows = New-Object System.Collections.Generic.List[object]
$full = New-Object System.Collections.Generic.List[string]
foreach ($path in ($paths | Sort-Object -Unique)) {
    $keys = New-Set; $why = New-Object System.Collections.Generic.List[string]; $fullWhy = ''; $hint = ''; $state = ''
    $change = $changes[$path]; $isCs = $path.EndsWith('.cs')
    if (-not $path.EndsWith('.uid') -and -not $path.EndsWith('.import')) { foreach ($h in $manualRules) { if ($h.Regex.IsMatch($path)) { $hint = $h.Hint } } }
    if ($nothing.IsMatch($path)) { $rows.Add([pscustomobject]@{ File = $path; Keys = @(); Why = 'kein Test'; Core = $false; State = 'nichts'; Hint = $hint }); continue }
    $core = $coreFiles.IsMatch($path)
    if ($isCs -and $change) {
        $change = [AffectedScan]::CodeOnly($change)
        if ($change.Lines.Count -eq 0) { $rows.Add([pscustomobject]@{ File = $path; Keys = @(); Why = 'nur Kommentare'; Core = $false; State = 'nichts'; Hint = '' }); continue }
    }

    if ($path -eq 'tools/mp_test.ps1') {
        $frame = $false
        for ($i = 0; $change -and $i -lt $change.Text.Count; $i++) {
            $t = $change.Text[$i]; $l = $change.TextLine[$i]; $found = @()
            if ($t.Trim().Length -eq 0 -or $t.TrimStart().StartsWith('#')) { continue }
            foreach ($p in $mpParts) { if ($l -ge $p.From -and $l -le $p.To) { $found = $p.Keys; break } }
            if (-not $found.Count) {
                $found = @([regex]::Matches($t, "(?:Add-Result|Test-\w+) '([a-z0-9_+]+)'") | ForEach-Object { $groupKeys[$_.Groups[1].Value] } | Where-Object { $_ })
                foreach ($m in [regex]::Matches($t, '\b(Test-\w+)')) { if ($mpFuncKeys[$m.Groups[1].Value]) { $found += $mpFuncKeys[$m.Groups[1].Value] } }
            }
            if ($found.Count) { foreach ($k in $found) { [void]$keys.Add('m:' + $k) } }
            elseif ($t -match '^\s+(''[a-z0-9_+]+'' = @|machines, |feature|steps)' -or $t -match '\$script:GroupKeys = ' -or $t.Trim() -match '^[{}()]*$') { }
            else { $frame = $true }
        }
        if ($keys.Count) { $why.Add('Prüfungen dieser Schlüssel') }
        if ($frame) { $fullWhy = 'Rahmen des Mehrspieler-Tests (mp_test.ps1)' }
    }
    elseif ($path.StartsWith('src/Tour/') -and -not $hint) {
        $own = @(if ($membersOf.ContainsKey($path)) { $membersOf[$path] })
        $names = @(if ($change -and $own.Count) { [AffectedScan]::Names([AffectedScan]::Touched($membersOf[$path], $change)) })
        $many = @()
        foreach ($n in $names) {
            if (-not $owners.ContainsKey($n)) { continue }
            if ($owners[$n].Count -gt $MaxHelperKeys) { $many += "$n ($($owners[$n].Count) Schlüssel)" } else { $keys.UnionWith($owners[$n]) }
        }
        if ($many.Count) { $fullWhy = "Helfer vieler Schritte: $($many -join ', ')" }
        if ($keys.Count) { $why.Add('Schritt') }
        else {
            # Nobody calls what changed (or the file is gone): every step that begins in this file.
            $here = @($own | ForEach-Object { $_.Name })
            foreach ($r in $roots.GetEnumerator()) { foreach ($x in $r.Value) { if ($here -contains $x) { [void]$keys.Add($r.Key) } } }
            if ($keys.Count) { $why.Add('Schritte dieser Datei') }
        }
    }
    else {
        foreach ($r in @(Get-Rules $path)) {
            foreach ($k in $r.Tour) { if ($k -eq 'intro' -or $tourKeys -contains $k) { [void]$keys.Add('t:' + $k) } }
            foreach ($k in $r.Mp) { if ($mpKeys -contains $k) { [void]$keys.Add('m:' + $k) } }
            $why.Add($r.Name)
        }
        $nameHits = @()
        if ($isCs -and $path.StartsWith('src/') -and $change) {
            $file = Join-Path $Root $path
            if (Test-Path -LiteralPath $file) {
                if (-not $declared) { $declared = [AffectedScan]::Declared(@('Core', 'Game', 'Main', 'Net', 'UI', 'World' | ForEach-Object { [IO.Directory]::GetFiles((Join-Path $Root "src\$_"), '*.cs', 'AllDirectories') } | ForEach-Object { $_ })) }
                $members = if ($path -eq 'src/Main/Main.cs') { $mainMembers } else { [AffectedScan]::Members($path, [IO.File]::ReadAllText($file)) }
                $touched = [AffectedScan]::Touched($members, $change)
                $nameHits = @([AffectedScan]::Hits([AffectedScan]::Names($touched), $mentions, $declared, $MaxNameKeys, $keys))
            }
        }
        elseif ($path -match '^data/[^/]+\.json$' -and $change) {
            # The entry a changed line belongs to: the last "id" at or before it; steps that name it.
            $file = Join-Path $Root $path; $ids = New-Set
            if (Test-Path -LiteralPath $file) {
                $dataLines = [IO.File]::ReadAllLines($file)
                foreach ($l in $change.Lines) {
                    for ($j = [Math]::Min($l, $dataLines.Count) - 1; $j -ge 0; $j--) { if ($dataLines[$j] -match '"id"\s*:\s*"([a-z0-9_.]+)"') { [void]$ids.Add($Matches[1]); break } }
                }
            }
            foreach ($id in $ids) { $q = '"' + $id + '"'; if ($mentions.ContainsKey($q) -and $mentions[$q].Count -le $MaxNameKeys) { $keys.UnionWith($mentions[$q]); $nameHits += $id } }
        }
        if ($path -eq 'src/Main/Main.cs' -and $change) {
            # Lines of the step lists give their key, everything else here is frame.
            $frame = $false
            $touchedSteps = @([AffectedScan]::Touched($mainMembers, $change) | Where-Object { $_.Name -and $owners.ContainsKey($_.Name) })
            for ($i = 0; $i -lt $change.Text.Count; $i++) {
                $t = $change.Text[$i]; $l = $change.TextLine[$i]; $hit = $false
                if ($l -ge $tourLine0 -and $l -le $tourLine1 + 1) { foreach ($m in [regex]::Matches($t, '\("([a-z0-9]+)",\s*Tour')) { $hit = $true; if ($tourKeys -contains $m.Groups[1].Value) { [void]$keys.Add('t:' + $m.Groups[1].Value) } } }
                foreach ($m in [regex]::Matches($t, 'MpRuns\("([a-z0-9_]+)"\)')) { $hit = $true; if ($mpKeys -contains $m.Groups[1].Value) { [void]$keys.Add('m:' + $m.Groups[1].Value) } }
                if (-not $hit -and $t -match '^\s*if \(role (is|==) "') {
                    foreach ($m in [regex]::Matches($t, '"([a-z0-9]+)"')) { if ($roleMethod.ContainsKey($m.Groups[1].Value)) { $hit = $true; foreach ($r in $roots.GetEnumerator()) { if ($r.Value.Contains($roleMethod[$m.Groups[1].Value])) { [void]$keys.Add($r.Key) } } } }
                }
                if (-not $hit) { foreach ($s in $touchedSteps) { if ($l -ge $s.From -and $l -le $s.To -and $owners[$s.Name].Count -le $MaxHelperKeys) { $hit = $true; $keys.UnionWith($owners[$s.Name]) } } }
                if (-not $hit) { $frame = $true }
            }
            if ($keys.Count) { $why.Add('Schrittliste') }
            if ($frame) { $fullWhy = @($fullRules | Where-Object { $_.Regex.IsMatch($path) })[0].Why }
        }
        else { foreach ($f in $fullRules) { if ($f.Regex.IsMatch($path)) { $fullWhy = $f.Why } } }
        if ($nameHits.Count) { $why.Add('Namen in Schritten: ' + ((@($nameHits | Select-Object -First 4)) -join ', ') + $(if ($nameHits.Count -gt 4) { ' ...' })) }
    }

    if ($fullWhy) { $full.Add("${path}: $fullWhy") }
    # Core-only files (tests themselves, tools) are known; code without any key is not.
    if (-not $keys.Count -and -not $fullWhy -and -not $hint -and -not ($path -match '^tools/(CoreTests|LangTool)/')) { $state = 'unbekannt' }
    if (-not $why.Count) { $why.Add($(if ($fullWhy) { $fullWhy } elseif ($state) { 'kein Eintrag in test_map.json' } elseif ($hint) { 'von Hand' } else { 'nur Core-Tests' })) }
    $rows.Add([pscustomobject]@{ File = $path; Keys = @($keys | Sort-Object); Why = ($why -join '; '); Core = $core; State = $state; Hint = $hint })
}

# ---------------------------------------------------------------- result

$allKeys = New-Set; foreach ($r in $rows) { foreach ($k in $r.Keys) { [void]$allKeys.Add($k) } }
$tour = @(@('intro') + $tourKeys | Where-Object { $allKeys.Contains('t:' + $_) })
$mp = @($mpKeys | Where-Object { $allKeys.Contains('m:' + $_) })
$share = ($tour.Count + $mp.Count) / ($tourKeys.Count + $mpKeys.Count)
if ($share -gt $MaxShare) { $full.Add(('{0} von {1} Schlüsseln betroffen' -f ($tour.Count + $mp.Count), ($tourKeys.Count + $mpKeys.Count))) }
$needCore = @($rows | Where-Object { $_.Core }).Count -gt 0
$unknown = @($rows | Where-Object { $_.State -eq 'unbekannt' } | ForEach-Object { $_.File })
$hints = @($rows | Where-Object { $_.Hint } | Group-Object Hint | ForEach-Object { "$($_.Name): $(@($_.Group | ForEach-Object { $_.File } | Select-Object -First 3) -join ', ')$(if ($_.Count -gt 3) { " (+$($_.Count - 3))" })" })
$ps = 'powershell -NoProfile -ExecutionPolicy Bypass -File tools\test_parallel.ps1'
$fullCommand = $ps
$command = ''
if ($tour.Count -or $mp.Count) {
    # Without -TourShards 0 / -MpShards 0 the kind without keys would run completely.
    $command = $ps
    $command += $(if ($tour.Count) { ' -Only ' + ($tour -join ',') } else { ' -TourShards 0' })
    $command += $(if ($mp.Count) { ' -MpOnly ' + ($mp -join ',') } else { ' -MpShards 0' })
    if (-not $needCore) { $command += ' -SkipCore' }
}
elseif ($needCore) { $command = 'dotnet run --project tools/CoreTests' }

if ($Json) {
    [pscustomobject]@{
        base = $Base; head = $(if ($WorkTree) { 'worktree' } else { $headRef }); core = $needCore; tour = $tour; mp = $mp
        fullRecommended = ($full.Count -gt 0); fullReasons = @($full); unknown = $unknown; manual = $hints; warnings = $warnings
        command = $command; fullCommand = $fullCommand
        files = @($rows | ForEach-Object { [pscustomobject]@{ file = $_.File; tour = @($_.Keys | Where-Object { $_.StartsWith('t:') } | ForEach-Object { $_.Substring(2) }); mp = @($_.Keys | Where-Object { $_.StartsWith('m:') } | ForEach-Object { $_.Substring(2) }); core = $_.Core; why = $_.Why; state = $_.State } })
    } | ConvertTo-Json -Depth 5
    return
}

"$Base .. $(if ($WorkTree) { 'Arbeitsordner' } else { $headRef }): $($rows.Count) Dateien, $(@($rows | Where-Object { $_.State -eq 'nichts' }).Count) davon ohne Test"
if ($Files) {
    foreach ($r in $rows) {
        if ($r.State -eq 'nichts') { continue }
        $t = @($r.Keys | Where-Object { $_.StartsWith('t:') } | ForEach-Object { $_.Substring(2) }) -join ','
        $m = @($r.Keys | Where-Object { $_.StartsWith('m:') } | ForEach-Object { $_.Substring(2) }) -join ','
        "  $($r.File)  [$($r.Why)]$(if ($t) { "`n      Rundgang: $t" })$(if ($m) { "`n      Mehrspieler: $m" })"
    }
}
"Core-Tests:  $(if ($needCore) { 'ja' } else { 'nein' })"
"Rundgang:    $(if ($tour.Count) { "$($tour.Count): $($tour -join ',')" } else { '-' })"
"Mehrspieler: $(if ($mp.Count) { "$($mp.Count): $($mp -join ',')" } else { '-' })"
if ($unknown.Count) { "UNBEKANNT (kein Schlüssel gefunden, in tools/test_map.json eintragen):"; $unknown | ForEach-Object { "  $_" } }
foreach ($h in $hints) { "Von Hand:    $h" }
foreach ($w in $warnings) { "Achtung:     $w" }
if ($command) { "Befehl:      $command" } else { 'Befehl:      keiner nötig' }
if ($full.Count) { "VOLLTEST EMPFOHLEN:"; $full | ForEach-Object { "  $_" }; "Volltest:    $fullCommand" }

} finally { if ($tempRoot -and (Test-Path $tempRoot)) { Remove-Item -Recurse -Force $tempRoot } }

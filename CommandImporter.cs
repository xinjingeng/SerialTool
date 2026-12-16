using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SerialToolWithBESLog
{
    internal static class CommandImporter
    {
        private static readonly HashSet<string> IgnoredIniSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SET", "SETTING", "SETTINGS", "CONFIG", "WINDOW", "PORT", "SERIAL", "COM", "OPTION", "OPTIONS", "GENERAL", "UI", "FONT", "LOG"
        };

        private static readonly HashSet<string> IgnoredIniKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Port", "PortName", "Com", "ComPort", "Baud", "BaudRate", "DataBits", "StopBits", "Parity",
            "HexSend", "HexShow", "HexDisplay", "ShowTime", "Timestamp", "AutoSend", "AutoMs", "Timer",
            "LineEnding", "Ending", "AddCrLf", "Width", "Height", "Left", "Top", "X", "Y", "Font", "FontSize",
            "Encoding", "Language", "Version", "PortCount", "PaneLayout", "ShowKeyword", "ShowQuick", "SilentSave",
            "LibraryChannel", "PaneColWeights", "PaneRowWeights"
        };

        public static List<Shortcut> ImportFile(string filePath, out int skipped)
        {
            string text = ReadTextSmart(filePath);
            string ext = Path.GetExtension(filePath) ?? "";
            string defaultGroup = Path.GetFileNameWithoutExtension(filePath);
            if (string.IsNullOrWhiteSpace(defaultGroup)) defaultGroup = "导入指令";
            return ImportText(text, ext, defaultGroup, out skipped);
        }

        public static List<Shortcut> ImportText(string text, string extension, string defaultGroup, out int skipped)
        {
            skipped = 0;
            if (string.IsNullOrWhiteSpace(text)) return new List<Shortcut>();

            string trimmed = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            string ext = (extension ?? "").ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(defaultGroup)) defaultGroup = "导入指令";

            // 1. SerialTool 导出的 Base64 INI
            if (trimmed.StartsWith("[SerialTool]", StringComparison.OrdinalIgnoreCase))
            {
                int idx = trimmed.IndexOf("Data=", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    string b64 = trimmed.Substring(idx + 5).Trim();
                    string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                    return Shortcut.Parse(decoded);
                }
            }

            // 2. JSON 格式
            if (ext == ".json" || trimmed.StartsWith("{") || trimmed.StartsWith("["))
            {
                var jsonItems = TryParseJson(trimmed, defaultGroup, out skipped);
                if (jsonItems != null && jsonItems.Count > 0) return PostProcessImported(jsonItems, ref skipped);
                skipped = 0;
            }

            // 3. INI / CFG / SSCOM 格式
            if (ext == ".ini" || ext == ".cfg" || ext == ".conf" || LooksLikeIni(trimmed))
            {
                var iniItems = ParseIni(trimmed, defaultGroup, out skipped);
                if (iniItems.Count > 0) return PostProcessImported(iniItems, ref skipped);
                skipped = 0;
            }

            // 4. CSV / TSV 表格格式
            if (ext == ".csv" || ext == ".tsv" || LooksLikeCsv(trimmed))
            {
                char sep = ext == ".tsv" ? '\t' : DetectDelimiter(trimmed);
                var csvItems = ParseDelimited(trimmed, sep, defaultGroup, out skipped);
                if (csvItems.Count > 0) return PostProcessImported(csvItems, ref skipped);
                skipped = 0;
            }

            // 5. SerialTool 原生文本或任意通用文本逐行解析
            if (trimmed.Contains("@group ") || trimmed.Contains("#@row "))
            {
                try
                {
                    var native = Shortcut.Parse(trimmed);
                    if (native.Count > 0) return native;
                }
                catch { }
            }

            var genericItems = ParseGenericLines(trimmed, defaultGroup, out skipped);
            return PostProcessImported(genericItems, ref skipped);
        }

        private static string ReadTextSmart(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0) return "";

            // BOM 检测
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

            // 尝试严格 UTF-8，失败则回退 GB18030 / 系统默认编码
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                try { return Encoding.GetEncoding("GB18030").GetString(bytes); }
                catch { return Encoding.Default.GetString(bytes); }
            }
        }

        private static bool LooksLikeIni(string text)
        {
            bool hasSection = false;
            int kvCount = 0;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]") && line.Length > 2) hasSection = true;
                else if (Regex.IsMatch(line, @"^N\d+=", RegexOptions.IgnoreCase)) return true;
                else if (line.Contains("=")) kvCount++;
            }
            return hasSection && kvCount > 0;
        }

        private static bool LooksLikeCsv(string text)
        {
            if (text.Contains("|") || text.Contains("@group ")) return false;
            int commaLines = 0, tabLines = 0, total = 0;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith("//") || line.StartsWith(";")) continue;
                total++;
                if (line.Contains("\t")) tabLines++;
                else if (line.Contains(",")) commaLines++;
                if (total >= 12) break;
            }
            return total >= 2 && (tabLines * 2 >= total || commaLines * 2 >= total);
        }

        private static char DetectDelimiter(string text)
        {
            int tabs = 0, commas = 0;
            foreach (string raw in text.Split('\n').Take(10))
            {
                if (raw.Contains('\t')) tabs++;
                if (raw.Contains(',')) commas++;
            }
            return tabs > commas ? '\t' : ',';
        }

        private static List<Shortcut> ParseIni(string text, string defaultGroup, out int skipped)
        {
            skipped = 0;
            var list = new List<Shortcut>();
            var indexedCmds = new Dictionary<int, string>();
            var indexedNames = new Dictionary<int, string>();
            var indexedHex = new Dictionary<int, bool>();
            var indexedDelay = new Dictionary<int, int>();

            string section = defaultGroup;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("//")) continue;
                if (line.StartsWith("[") && line.EndsWith("]") && line.Length > 2)
                {
                    section = line.Substring(1, line.Length - 2).Trim();
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0) { skipped++; continue; }
                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();
                if (val.Length == 0) continue;

                // SSCOM 经典格式: N1=H,55 AA 01,读版本  或  N1=A,AT+GMR,查版本
                if (Regex.IsMatch(key, @"^N\d+$", RegexOptions.IgnoreCase))
                {
                    var item = ParseSscomValue(val, defaultGroup);
                    if (item != null) list.Add(item);
                    else skipped++;
                    continue;
                }

                // 编号配对格式: Cmd1/Send1/Data1/S1 + Name1/Note1/Title1/B1 + Hex1/H1 + Delay1/D1
                var m = Regex.Match(key, @"^(cmd|command|send|data|str|s|name|label|note|title|b|hex|h|delay|d)(\d+)$", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    string prefix = m.Groups[1].Value.ToLowerInvariant();
                    int num = int.Parse(m.Groups[2].Value);
                    if (prefix == "cmd" || prefix == "command" || prefix == "send" || prefix == "data" || prefix == "str" || prefix == "s")
                        indexedCmds[num] = val;
                    else if (prefix == "name" || prefix == "label" || prefix == "note" || prefix == "title" || prefix == "b")
                        indexedNames[num] = val;
                    else if (prefix == "hex" || prefix == "h")
                    {
                        bool? h = ParseBoolLike(val);
                        if (h.HasValue) indexedHex[num] = h.Value;
                    }
                    else if (prefix == "delay" || prefix == "d")
                    {
                        int d;
                        if (int.TryParse(val, out d) && d >= 0 && d <= 3600000) indexedDelay[num] = d;
                    }
                    continue;
                }

                if (IgnoredIniSections.Contains(section) || IgnoredIniKeys.Contains(key)) continue;

                string groupName = string.IsNullOrWhiteSpace(section) ? defaultGroup : section;
                var sc = BuildShortcut(groupName, key, val, null, 0, 1000);
                if (sc != null) list.Add(sc);
                else skipped++;
            }

            foreach (var kv in indexedCmds.OrderBy(k => k.Key))
            {
                string body = kv.Value;
                string label = indexedNames.ContainsKey(kv.Key) && indexedNames[kv.Key].Length > 0
                    ? indexedNames[kv.Key]
                    : MakeDefaultLabel(body);
                bool? hex = indexedHex.ContainsKey(kv.Key) ? (bool?)indexedHex[kv.Key] : null;
                int delay = indexedDelay.ContainsKey(kv.Key) ? indexedDelay[kv.Key] : 1000;
                var sc = BuildShortcut(defaultGroup, label, body, hex, 0, delay);
                if (sc != null) list.Add(sc);
                else skipped++;
            }

            return list;
        }

        private static Shortcut ParseSscomValue(string val, string group)
        {
            // 常见格式:
            // H,55 AA 01,名称
            // H,55 AA 01,名称,1000
            // H,1000,55 AA 01,名称
            // A,读软件版本,1000   (SSCOM 成对行：奇数行写中文说明，偶数行写 HEX/英文指令)
            // H,55 AA 02 01 01 01 00 00 00 FF
            var parts = SplitCsvLine(val, ',');
            if (parts.Count >= 2)
            {
                string first = parts[0].Trim();
                bool? hex = ParseSscomType(first);
                if (hex.HasValue)
                {
                    int delay = 1000;
                    var meaningful = new List<string>();
                    for (int i = 1; i < parts.Count; i++)
                    {
                        string token = parts[i].Trim();
                        if (token.Length == 0) continue;
                        int num;
                        if (int.TryParse(token, out num) && num >= 0 && num <= 3600000)
                        {
                            // 纯数字通常是延时/标志，不当作按钮名称
                            if (num >= 10) delay = num;
                            continue;
                        }
                        meaningful.Add(token);
                    }
                    if (meaningful.Count == 0) return null;
                    if (meaningful.Count == 1)
                    {
                        string only = meaningful[0];
                        return BuildShortcut(group, MakeDefaultLabel(only), only, hex, 0, delay);
                    }
                    // 多个有效字段：优先把中文作为按钮名，指令放指令框
                    string label = null, body = null;
                    foreach (var t in meaningful)
                    {
                        if (label == null && IsChineseLabelCandidate(t)) label = t;
                        else if (body == null) body = t;
                    }
                    if (body == null) { body = meaningful[0]; label = meaningful[1]; }
                    else if (label == null) { body = meaningful[0]; label = meaningful[1]; }
                    return BuildShortcut(group, label, body, hex, 0, delay);
                }
            }
            return BuildShortcut(group, MakeDefaultLabel(val), val, null, 0, 1000);
        }

        private static bool ContainsCjk(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= '\u4e00' && c <= '\u9fff') return true;
            }
            return false;
        }

        private static bool IsPureNumber(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            int n;
            return int.TryParse(s.Trim(), out n);
        }

        private static bool LooksLikeHexBytes(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            var tokens = s.Trim().Split(new[] { ' ', '\t', ',', '-', ';' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2) return false;
            for (int i = 0; i < tokens.Length; i++)
            {
                string t = tokens[i];
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t.Substring(2);
                if (t.Length != 2) return false;
                for (int j = 0; j < 2; j++)
                {
                    char c = t[j];
                    bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                    if (!isHex) return false;
                }
            }
            return true;
        }

        private static bool IsChineseLabelCandidate(string s)
        {
            if (!ContainsCjk(s)) return false;
            string t = s.Trim();
            if (t.Contains("{参数}") || t.StartsWith("@hex ", StringComparison.OrdinalIgnoreCase) || t.StartsWith("@text ", StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }

        private static List<Shortcut> PostProcessImported(List<Shortcut> raw, ref int skipped)
        {
            if (raw == null || raw.Count == 0) return raw;

            // 先检测并合并“上一条为纯中文说明、下一条为实际指令”的成对条目（如 SSCOM 常见的 N1=中文, N2=HEX指令）
            var merged = new List<Shortcut>(raw.Count);
            int pairCount = 0;
            for (int i = 0; i < raw.Count; i++)
            {
                var cur = raw[i];
                if (i + 1 < raw.Count && cur.Hex != true && IsChineseLabelCandidate(cur.Body))
                {
                    var next = raw[i + 1];
                    bool nextIsCommand = !ContainsCjk(next.Body) && (next.Hex == true || LooksLikeHexBytes(next.Body) || !IsPureNumber(next.Body));
                    bool nextHasNoChineseLabel = !ContainsCjk(next.Label) || IsPureNumber(next.Label);
                    if (nextIsCommand && nextHasNoChineseLabel)
                    {
                        next.Label = SanitizeLabel(cur.Body);
                        if (!next.Hex.HasValue && LooksLikeHexBytes(next.Body)) next.Hex = true;
                        merged.Add(next);
                        pairCount++;
                        i++;
                        continue;
                    }
                }
                merged.Add(cur);
            }

            // 如果文件属于“中文标题 + 指令”配对格式，丢弃末尾或夹杂的孤立无指令纯中文说明行
            var final = new List<Shortcut>(merged.Count);
            foreach (var item in merged)
            {
                if (pairCount > 0 && item.Hex != true && IsChineseLabelCandidate(item.Body))
                {
                    skipped++;
                    continue;
                }
                if (IsPureNumber(item.Label))
                    item.Label = MakeDefaultLabel(item.Body);
                if (!item.Hex.HasValue && LooksLikeHexBytes(item.Body))
                    item.Hex = true;
                final.Add(item);
            }
            return final;
        }

        private static bool? ParseSscomType(string token)
        {
            if (token.Equals("H", StringComparison.OrdinalIgnoreCase) || token.Equals("HEX", StringComparison.OrdinalIgnoreCase) || token == "1")
                return true;
            if (token.Equals("A", StringComparison.OrdinalIgnoreCase) || token.Equals("S", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("ASCII", StringComparison.OrdinalIgnoreCase) || token.Equals("TEXT", StringComparison.OrdinalIgnoreCase) || token == "0")
                return false;
            return null;
        }

        private static List<Shortcut> ParseDelimited(string text, char sep, string defaultGroup, out int skipped)
        {
            skipped = 0;
            var rows = new List<List<string>>();
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (string.IsNullOrWhiteSpace(line)) continue;
                string trim = line.TrimStart();
                if (trim.StartsWith("#") || trim.StartsWith("//")) continue;
                var cols = SplitCsvLine(line, sep);
                if (cols.Count > 0) rows.Add(cols);
            }
            if (rows.Count == 0) return new List<Shortcut>();

            int iLabel = -1, iBody = -1, iHex = -1, iGroup = -1, iDelay = -1, iOrder = -1;
            int startRow = 0;
            if (DetectHeader(rows[0], out iLabel, out iBody, out iHex, out iGroup, out iDelay, out iOrder))
                startRow = 1;

            var list = new List<Shortcut>();
            for (int r = startRow; r < rows.Count; r++)
            {
                var cols = rows[r];
                string group = defaultGroup, label = "", body = "";
                bool? hex = null;
                int delay = 1000, order = 0;

                if (startRow == 1)
                {
                    if (iGroup >= 0 && iGroup < cols.Count && cols[iGroup].Trim().Length > 0) group = cols[iGroup].Trim();
                    if (iLabel >= 0 && iLabel < cols.Count) label = cols[iLabel].Trim();
                    if (iBody >= 0 && iBody < cols.Count) body = cols[iBody].Trim();
                    if (iHex >= 0 && iHex < cols.Count) hex = ParseBoolLike(cols[iHex].Trim());
                    if (iDelay >= 0 && iDelay < cols.Count) int.TryParse(cols[iDelay].Trim(), out delay);
                    if (iOrder >= 0 && iOrder < cols.Count) int.TryParse(cols[iOrder].Trim(), out order);
                }
                else
                {
                    var meaningful = new List<string>();
                    foreach (var rawCol in cols)
                    {
                        string token = rawCol.Trim();
                        if (token.Length == 0) continue;
                        bool? flag = ParseSscomType(token);
                        if (flag.HasValue && (token.Length <= 5))
                        {
                            if (!hex.HasValue) hex = flag;
                            continue;
                        }
                        int num;
                        if (int.TryParse(token, out num) && num >= 0 && num <= 3600000)
                        {
                            if (num >= 10) delay = num;
                            continue;
                        }
                        meaningful.Add(token);
                    }
                    if (meaningful.Count == 1)
                    {
                        body = meaningful[0];
                        label = MakeDefaultLabel(body);
                    }
                    else if (meaningful.Count >= 2)
                    {
                        foreach (var t in meaningful)
                        {
                            if (label.Length == 0 && IsChineseLabelCandidate(t)) label = t;
                            else if (body.Length == 0) body = t;
                        }
                        if (body.Length == 0) { label = meaningful[0]; body = meaningful[1]; }
                        else if (label.Length == 0) { label = meaningful[0]; body = meaningful[1]; }
                    }
                }

                if (label.Length == 0 && body.Length > 0) label = MakeDefaultLabel(body);
                var sc = BuildShortcut(group, label, body, hex, order, delay);
                if (sc != null) list.Add(sc);
                else skipped++;
            }
            return list;
        }

        private static bool DetectHeader(List<string> header, out int iLabel, out int iBody, out int iHex, out int iGroup, out int iDelay, out int iOrder)
        {
            iLabel = iBody = iHex = iGroup = iDelay = iOrder = -1;
            int hits = 0;
            for (int i = 0; i < header.Count; i++)
            {
                string h = header[i].Trim().ToLowerInvariant();
                if (iLabel < 0 && (h == "name" || h == "label" || h == "title" || h == "名称" || h == "按钮" || h == "按钮名称" || h == "标题" || h == "备注"))
                { iLabel = i; hits++; }
                else if (iBody < 0 && (h == "cmd" || h == "command" || h == "body" || h == "data" || h == "send" || h == "text" || h == "指令" || h == "指令内容" || h == "命令" || h == "内容" || h == "数据"))
                { iBody = i; hits++; }
                else if (iHex < 0 && (h == "hex" || h == "mode" || h == "type" || h == "format" || h == "十六进制" || h == "格式" || h == "模式"))
                { iHex = i; hits++; }
                else if (iGroup < 0 && (h == "group" || h == "category" || h == "分组" || h == "分类"))
                { iGroup = i; hits++; }
                else if (iDelay < 0 && (h == "delay" || h == "interval" || h == "ms" || h == "延时" || h == "延时 ms" || h == "延迟" || h == "间隔"))
                { iDelay = i; hits++; }
                else if (iOrder < 0 && (h == "order" || h == "index" || h == "seq" || h == "顺序" || h == "序号"))
                { iOrder = i; hits++; }
            }
            return hits >= 1 && (iBody >= 0 || iLabel >= 0);
        }

        private static List<string> SplitCsvLine(string line, char sep)
        {
            var result = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else sb.Append(c);
                }
                else
                {
                    if (c == '"' && sb.Length == 0) inQuotes = true;
                    else if (c == sep) { result.Add(sb.ToString()); sb.Clear(); }
                    else sb.Append(c);
                }
            }
            result.Add(sb.ToString());
            return result;
        }

        private static List<Shortcut> ParseGenericLines(string text, string defaultGroup, out int skipped)
        {
            skipped = 0;
            var list = new List<Shortcut>();
            string group = defaultGroup;
            int order = 0, delay = 1000;
            bool selected = false;

            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("#@row "))
                {
                    var fields = line.Split(' ');
                    if (fields.Length == 4 && int.TryParse(fields[1], out order) && int.TryParse(fields[2], out delay))
                        selected = fields[3] == "1";
                    continue;
                }
                if (line.StartsWith("#") || line.StartsWith("//") || line.StartsWith(";")) continue;
                if (line.StartsWith("@group ", StringComparison.OrdinalIgnoreCase))
                {
                    string g = line.Substring(7).Trim();
                    if (g.Length > 0) group = g;
                    continue;
                }
                if (line.StartsWith("[") && line.EndsWith("]") && line.Length > 2 && !line.Contains(","))
                {
                    group = line.Substring(1, line.Length - 2).Trim();
                    continue;
                }

                string label, body;
                int pipe = line.IndexOf('|');
                int tab = line.IndexOf('\t');
                if (pipe > 0)
                {
                    label = line.Substring(0, pipe).Trim();
                    body = line.Substring(pipe + 1).Trim();
                }
                else if (tab > 0)
                {
                    label = line.Substring(0, tab).Trim();
                    body = line.Substring(tab + 1).Trim();
                }
                else
                {
                    body = line;
                    label = MakeDefaultLabel(body);
                }

                var sc = BuildShortcut(group, label, body, null, order, delay);
                if (sc != null)
                {
                    sc.Selected = selected;
                    list.Add(sc);
                }
                else skipped++;

                order = 0;
                delay = 1000;
                selected = false;
            }
            return list;
        }

        private static Shortcut BuildShortcut(string group, string label, string body, bool? hex, int order, int delay)
        {
            group = SanitizeLabel(string.IsNullOrWhiteSpace(group) ? "导入指令" : group.Trim());
            body = (body ?? "").Trim();
            if (body.Length == 0) return null;

            if (body.StartsWith("@hex ", StringComparison.OrdinalIgnoreCase)) { hex = true; body = body.Substring(5).Trim(); }
            else if (body.StartsWith("HEX:", StringComparison.OrdinalIgnoreCase)) { hex = true; body = body.Substring(4).Trim(); }
            else if (body.StartsWith("@text ", StringComparison.OrdinalIgnoreCase)) { hex = false; body = body.Substring(6).Trim(); }
            else if (body.StartsWith("TEXT:", StringComparison.OrdinalIgnoreCase)) { hex = false; body = body.Substring(5).Trim(); }
            else if (body.StartsWith("ASCII:", StringComparison.OrdinalIgnoreCase)) { hex = false; body = body.Substring(6).Trim(); }

            if (body.Length == 0) return null;
            label = SanitizeLabel(string.IsNullOrWhiteSpace(label) ? MakeDefaultLabel(body) : label.Trim());
            if (label.Length == 0) label = MakeDefaultLabel(body);

            if (hex == true && !body.Contains("{参数}"))
            {
                try { SerialPortPane.ParseHex(body); }
                catch { hex = false; }
            }

            if (order < 0) order = 0;
            if (delay < 0 || delay > 3600000) delay = 1000;

            return new Shortcut
            {
                Group = group,
                Label = label,
                Body = body,
                Hex = hex,
                Order = order,
                Delay = delay
            };
        }

        private static string SanitizeLabel(string s)
        {
            s = s.Replace("|", "/").Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.StartsWith("#") || s.StartsWith("@group ", StringComparison.OrdinalIgnoreCase))
                s = "_" + s;
            return s;
        }

        private static string MakeDefaultLabel(string body)
        {
            string s = (body ?? "").Trim();
            if (s.Length > 20) s = s.Substring(0, 20) + "…";
            return SanitizeLabel(s);
        }

        private static bool? ParseBoolLike(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim().ToLowerInvariant();
            if (s == "true" || s == "1" || s == "yes" || s == "y" || s == "hex" || s == "h" || s == "是") return true;
            if (s == "false" || s == "0" || s == "no" || s == "n" || s == "text" || s == "ascii" || s == "a" || s == "str" || s == "否") return false;
            return null;
        }

        // ---- 轻量内置 JSON 解析器（零外部依赖） ----

        private static List<Shortcut> TryParseJson(string text, string defaultGroup, out int skipped)
        {
            skipped = 0;
            object root;
            try
            {
                int pos = 0;
                root = JsonParseValue(text, ref pos);
            }
            catch { return null; }

            var list = new List<Shortcut>();
            ExtractFromJson(root, defaultGroup, list, ref skipped);
            return list;
        }

        private static void ExtractFromJson(object node, string group, List<Shortcut> list, ref int skipped)
        {
            var arr = node as List<object>;
            if (arr != null)
            {
                foreach (var item in arr)
                {
                    if (item is string)
                    {
                        string body = (string)item;
                        var sc = BuildShortcut(group, MakeDefaultLabel(body), body, null, 0, 1000);
                        if (sc != null) list.Add(sc); else skipped++;
                    }
                    else if (item is Dictionary<string, object>)
                    {
                        var sc = ShortcutFromJsonObject((Dictionary<string, object>)item, group);
                        if (sc != null) list.Add(sc); else skipped++;
                    }
                }
                return;
            }

            var obj = node as Dictionary<string, object>;
            if (obj == null) return;

            // 单条指令对象
            var single = ShortcutFromJsonObject(obj, group);
            if (single != null)
            {
                list.Add(single);
                return;
            }

            // 容器对象（如 {"commands":[...]} 或 {"分组名": {...}}）
            foreach (var kv in obj)
            {
                if (kv.Value is List<object>)
                {
                    string g = IsContainerKey(kv.Key) ? group : kv.Key;
                    ExtractFromJson(kv.Value, g, list, ref skipped);
                }
                else if (kv.Value is Dictionary<string, object>)
                {
                    ExtractFromJson(kv.Value, kv.Key, list, ref skipped);
                }
                else if (kv.Value is string)
                {
                    var sc = BuildShortcut(group, kv.Key, (string)kv.Value, null, 0, 1000);
                    if (sc != null) list.Add(sc); else skipped++;
                }
            }
        }

        private static bool IsContainerKey(string key)
        {
            string k = (key ?? "").ToLowerInvariant();
            return k == "commands" || k == "items" || k == "list" || k == "data" || k == "shortcuts" || k == "cmds";
        }

        private static Shortcut ShortcutFromJsonObject(Dictionary<string, object> obj, string defaultGroup)
        {
            string body = JsonGetString(obj, "body", "cmd", "command", "data", "text", "send", "value", "指令", "内容");
            if (string.IsNullOrWhiteSpace(body)) return null;
            string label = JsonGetString(obj, "label", "name", "title", "note", "名称", "标题");
            string group = JsonGetString(obj, "group", "category", "分组", "分类");
            if (string.IsNullOrWhiteSpace(group)) group = defaultGroup;

            bool? hex = null;
            object hexVal;
            if (JsonTryGet(obj, out hexVal, "hex", "isHex", "mode", "type", "格式"))
            {
                if (hexVal is bool) hex = (bool)hexVal;
                else if (hexVal != null) hex = ParseBoolLike(Convert.ToString(hexVal, CultureInfo.InvariantCulture));
            }

            int delay = 1000, order = 0;
            object numVal;
            if (JsonTryGet(obj, out numVal, "delay", "interval", "ms", "延时") && numVal != null)
                int.TryParse(Convert.ToString(numVal, CultureInfo.InvariantCulture), out delay);
            if (JsonTryGet(obj, out numVal, "order", "index", "seq", "顺序") && numVal != null)
                int.TryParse(Convert.ToString(numVal, CultureInfo.InvariantCulture), out order);

            return BuildShortcut(group, label, body, hex, order, delay);
        }

        private static string JsonGetString(Dictionary<string, object> obj, params string[] keys)
        {
            object val;
            if (JsonTryGet(obj, out val, keys) && val != null && !(val is Dictionary<string, object>) && !(val is List<object>))
                return Convert.ToString(val, CultureInfo.InvariantCulture);
            return null;
        }

        private static bool JsonTryGet(Dictionary<string, object> obj, out object val, params string[] keys)
        {
            foreach (var k in keys)
            {
                foreach (var kv in obj)
                {
                    if (kv.Key.Equals(k, StringComparison.OrdinalIgnoreCase))
                    {
                        val = kv.Value;
                        return true;
                    }
                }
            }
            val = null;
            return false;
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static object JsonParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON 意外结束");
            char c = s[i];
            if (c == '{') return JsonParseObject(s, ref i);
            if (c == '[') return JsonParseArray(s, ref i);
            if (c == '"') return JsonParseString(s, ref i);
            if (c == 't' && s.Substring(i).StartsWith("true")) { i += 4; return true; }
            if (c == 'f' && s.Substring(i).StartsWith("false")) { i += 5; return false; }
            if (c == 'n' && s.Substring(i).StartsWith("null")) { i += 4; return null; }
            int start = i;
            while (i < s.Length && "-0123456789.eE+".IndexOf(s[i]) >= 0) i++;
            if (i == start) throw new FormatException("JSON 语法错误");
            double d;
            if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                throw new FormatException("JSON 数字格式错误");
            return d;
        }

        private static Dictionary<string, object> JsonParseObject(string s, ref int i)
        {
            var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            i++; // '{'
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return dict; }
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                string key = JsonParseString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("JSON 缺少冒号");
                i++;
                dict[key] = JsonParseValue(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; return dict; }
                throw new FormatException("JSON 对象未闭合");
            }
            throw new FormatException("JSON 对象未闭合");
        }

        private static List<object> JsonParseArray(string s, ref int i)
        {
            var list = new List<object>();
            i++; // '['
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (i < s.Length)
            {
                list.Add(JsonParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; return list; }
                throw new FormatException("JSON 数组未闭合");
            }
            throw new FormatException("JSON 数组未闭合");
        }

        private static string JsonParseString(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') throw new FormatException("JSON 缺少引号");
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\' && i < s.Length)
                {
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 <= s.Length)
                            {
                                int code = Convert.ToInt32(s.Substring(i, 4), 16);
                                sb.Append((char)code);
                                i += 4;
                            }
                            break;
                        default: sb.Append(e); break;
                    }
                }
                else sb.Append(c);
            }
            throw new FormatException("JSON 字符串未闭合");
        }
    }
}

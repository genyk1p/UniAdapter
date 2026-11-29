using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UniAdapterMod.Core;

namespace UniAdapterMod.Tests
{
    /// <summary>The model numbers (generated part config) and the model's answers (adapter_r2_out.csv).</summary>
    static class ModelSource
    {
        static string root;
        static AdapterModel model;
        static Dictionary<(string, string), Dictionary<string, string>> rows;

        public static string Root
        {
            get
            {
                if (root != null) return root;
                var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "tools", "wolf_economy")))
                    dir = dir.Parent;
                root = dir?.FullName ?? throw new DirectoryNotFoundException("repo root with tools/wolf_economy");
                return root;
            }
        }

        public static string PartCfg =>
            Path.Combine(Root, "KSPMods", "UniAdapter", "GameData", "UniAdapter", "Parts", "uniAdapter.cfg");

        public static RawNode PartNode => ParseCfg(File.ReadAllText(PartCfg)).All("PART").Single();

        public static RawNode ModuleNode => PartNode.All("MODULE").Single(n => n.Get("name") == "UniAdapter");

        public static AdapterModel Model => model ?? (model = AdapterModel.Parse(ModuleNode));

        /// <summary>A row of adapter_r2_out.csv by section and key; columns by header name (value, median, p25...).</summary>
        public static Dictionary<string, string> Row(string section, string key)
        {
            LoadRows();
            if (!rows.TryGetValue((section, key), out var row))
                throw new KeyNotFoundException($"adapter_r2_out.csv: no row {section},{key}");
            return row;
        }

        /// <summary>All rows of a section of adapter_r2_out.csv (file order is not kept).</summary>
        public static IEnumerable<Dictionary<string, string>> Rows(string section)
        {
            LoadRows();
            return rows.Where(r => r.Key.Item1 == section).Select(r => r.Value).ToList();
        }

        static void LoadRows()
        {
            if (rows == null)
            {
                rows = new Dictionary<(string, string), Dictionary<string, string>>();
                var lines = ReadCsv(Path.Combine(Root, "tools", "wolf_economy", "economy", "adapter_r2_out.csv"));
                var header = lines[0];
                foreach (var l in lines.Skip(1))
                {
                    var d = new Dictionary<string, string>();
                    for (int i = 0; i < header.Count && i < l.Count; i++) d[header[i]] = l[i];
                    rows[(l[0], l[1])] = d;
                }
            }
        }

        public static double Num(string section, string key, string column) =>
            double.Parse(Row(section, key)[column], NumberStyles.Float, CultureInfo.InvariantCulture);

        /// <summary>The <paramref name="index"/>-th number in the "value" column of a reviewer's CSV
        /// (section,key,value,note), e.g. adapter_r2_reviewC_calc_out.csv: "76.73 кг" -> 76.73; "35.7 т; 73904 ф" ->
        /// 35.7 (index 0), 73904 (index 1).</summary>
        public static double ReviewNum(string file, string section, string key, int index = 0)
        {
            foreach (var l in ReadCsv(Path.Combine(Root, "tools", "wolf_economy", "economy", file)))
                if (l.Count > 2 && l[0] == section && l[1] == key)
                {
                    var numbers = System.Text.RegularExpressions.Regex.Matches(l[2], @"\d+(\.\d+)?");
                    return double.Parse(numbers[index].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
                }
            throw new KeyNotFoundException($"{file}: no row {section},{key}");
        }

        /// <summary>KSP config text -> RawNode (enough for the generated file: key = value, name { }, // comments).</summary>
        public static RawNode ParseCfg(string text)
        {
            var top = new RawNode();
            var stack = new Stack<RawNode>();
            stack.Push(top);
            string pendingName = null;
            foreach (var raw in text.Split('\n'))
            {
                string line = raw;
                int c = line.IndexOf("//", StringComparison.Ordinal);
                if (c >= 0) line = line.Substring(0, c);
                line = line.Trim();
                if (line.Length == 0) continue;
                if (line == "{")
                {
                    var n = new RawNode();
                    stack.Peek().Nodes.Add(new KeyValuePair<string, RawNode>(pendingName, n));
                    stack.Push(n);
                    pendingName = null;
                }
                else if (line == "}") stack.Pop();
                else if (line.Contains("="))
                {
                    int e = line.IndexOf('=');
                    stack.Peek().Values.Add(new KeyValuePair<string, string>(line.Substring(0, e).Trim(),
                        line.Substring(e + 1).Trim()));
                }
                else pendingName = line;
            }
            return top;
        }

        static List<List<string>> ReadCsv(string path)
        {
            var result = new List<List<string>>();
            var row = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false;
            string s = File.ReadAllText(path, Encoding.UTF8);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (quoted)
                {
                    if (ch == '"' && i + 1 < s.Length && s[i + 1] == '"') { cell.Append('"'); i++; }
                    else if (ch == '"') quoted = false;
                    else cell.Append(ch);
                }
                else if (ch == '"') quoted = true;
                else if (ch == ',') { row.Add(cell.ToString()); cell.Clear(); }
                else if (ch == '\n')
                {
                    row.Add(cell.ToString().TrimEnd('\r')); cell.Clear();
                    result.Add(row); row = new List<string>();
                }
                else cell.Append(ch);
            }
            if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); result.Add(row); }
            return result;
        }
    }
}

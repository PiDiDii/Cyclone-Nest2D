using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace CycloneNest2D.Core;

/// <summary>A literal-only copy of the process tables in a user-selected NCEX.</summary>
public sealed class NcexTechnologyTemplate
{
    private static readonly XNamespace Wh = "http://www.weihong.com.cn/cadcam";
    private readonly Dictionary<int, Layer> _layers;
    internal sealed record Layer(int Index, int Color, string Literal, string? UsedLiteral, string? UnusedLiteral,
        bool Counterbore, bool Usable);

    private NcexTechnologyTemplate(Dictionary<int, Layer> layers) => _layers = layers;
    public IReadOnlyList<int> UsableLayers => _layers.Values.Where(x => x.Usable).Select(x => x.Index).Order().ToArray();
    public int LayerColor(int index) => _layers[index].Color;

    public static NcexTechnologyTemplate Load(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        string Read(string name)
        {
            var entries = zip.Entries.Where(e => e.FullName == name).ToArray();
            if (entries.Length != 1 || entries[0].Length > 8 * 1024 * 1024)
                throw new InvalidDataException($"Thiếu hoặc sai thành phần {name}.");
            using var input = entries[0].Open();
            using var reader = new StreamReader(input, new UTF8Encoding(false, true), true);
            return reader.ReadToEnd();
        }

        string xml = Read("CAD/Technology.xml");
        using var xr = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 8 * 1024 * 1024
        });
        var root = XElement.Load(xr);
        if (root.Name != Wh + "Technology") throw new InvalidDataException("Sai định dạng bảng công nghệ NCEX.");
        var layers = new Dictionary<int, Layer>();
        var tables = new Dictionary<int, LiteralTable>();
        foreach (var node in root.Elements(Wh + "Layer"))
        {
            string parameters = (string?)node.Attribute("params") ?? "";
            var match = Regex.Match(parameters, @"^\s*\[([0-7])\]\s*=\s*(?=\{)");
            if (!match.Success || !int.TryParse((string?)node.Attribute("color"), out int color) ||
                color is < 0 or > 0xFFFFFF)
                throw new InvalidDataException("Chỉ hỗ trợ bảng công nghệ NCEX gồm 8 lớp hợp lệ.");
            int index = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var reader = new LiteralReader(parameters, match.Length);
            var table = reader.ReadTable();
            string literal = parameters[match.Length..reader.Position];
            if (!Regex.IsMatch(parameters[reader.Position..], @"^\s*,?\s*$") ||
                !table.ScalarInt("Index", out int declared) || declared != index ||
                !table.ScalarInt("Color", out int declaredColor) || SwapColor(declaredColor) != color ||
                !tables.TryAdd(index, table))
                throw new InvalidDataException("Chỉ số hoặc màu của lớp công nghệ không khớp.");
            bool usable = (!table.ContainsKey("Enabled") || table.IsTrue("Enabled")) &&
                table.Child("Punch")?.ScalarInt("Type", out _) == true &&
                table.Child("Cut")?.Has("Speed", "Power", "Frequency", "Pressure") == true &&
                table.Child("NoFeelPunch")?.Has("Enabled") == true;
            string? used = null, unused = null;
            if (table.UsedSpan is { } span)
            {
                string prefix = parameters[match.Length..span.Start];
                string suffix = parameters[span.End..reader.Position];
                used = prefix + "true" + suffix;
                unused = prefix + "false" + suffix;
            }
            layers.Add(index, new Layer(index, color, literal, used, unused, table.Child("Counterbore") != null, usable));
        }
        if (layers.Count != 8 || !layers.Values.Any(l => l.Usable))
            throw new InvalidDataException("Mẫu NCEX thiếu bảng Punch/Cut hợp lệ.");

        // Compare the CAD tables with the CNC tables. Never copy or execute the
        // reference file's Lua functions or other executable statements.
        string global = Read("CNC/GlobalParam.zua");
        var gp = Regex.Match(global, @"\bGP\s*=\s*(?=\{)");
        if (!gp.Success) throw new InvalidDataException("Thiếu bảng GP trong NCEX tham chiếu.");
        var globals = new LiteralReader(global, gp.Length + gp.Index).ReadTable();
        foreach (var (index, table) in tables)
            if (globals.Child(index.ToString(CultureInfo.InvariantCulture)) is not { } other || !table.SameAs(other))
                throw new InvalidDataException("Bảng công nghệ CAD và CNC của mẫu tham chiếu không đồng bộ.");
        return new NcexTechnologyTemplate(layers);
    }

    private static int SwapColor(int c) => ((c & 255) << 16) | (c & 0xff00) | ((c >> 16) & 255);

    public NcexTechnologyProfile Map(int cutLayer, int? markLayer)
    {
        if (!_layers.TryGetValue(cutLayer, out var cut) || !cut.Usable ||
            markLayer is { } mark && (mark == cutLayer || !_layers.TryGetValue(mark, out var m) || !m.Usable))
            throw new InvalidDataException("Chọn lớp Cut và Mark khác nhau, có đầy đủ Punch/Cut.");
        return new(this, cutLayer, markLayer);
    }

    internal int Color(int index) => _layers[index].Color;
    private static string TableFor(Layer layer, int cut, int? mark) =>
        (layer.Index == cut || layer.Index == mark ? layer.UsedLiteral : layer.UnusedLiteral) ?? layer.Literal;

    internal string TechnologyXml(int cut, int? mark) => "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
        new XElement(Wh + "Technology", _layers.Values.OrderBy(l => l.Index).Select(l =>
            new XElement(Wh + "Layer", new XAttribute("color", l.Color),
                new XAttribute("params", $"[{l.Index}] = {TableFor(l, cut, mark)},")))).ToString(SaveOptions.DisableFormatting);

    internal string GlobalText(int cut, int? mark)
    {
        var s = new StringBuilder("GP = {\n");
        foreach (var l in _layers.Values.OrderBy(l => l.Index)) s.Append('[').Append(l.Index).Append("] = ").Append(TableFor(l, cut, mark)).Append(",\n");
        s.Append("};\nfunction GP.new(o,d)\n d = d or {}\n setmetatable(d, o)\n o.__index = o\n return d\nend\n");
        foreach (var l in _layers.Values.OrderBy(l => l.Index))
        {
            AppendAlias(100 + l.Index, l.Index, "PREPUNCH");
            if (l.Counterbore) AppendAlias(200 + l.Index, l.Index, "COUNTERBORE");
        }
        return s.ToString();
        void AppendAlias(int id, int index, string type) =>
            s.Append("GP[").Append(id).Append("] = GP.new(GP[").Append(index)
                .Append("], {Index=").Append(id).Append(", Type=[[").Append(type).Append("]]})\n");
    }

    // Reads only Lua table literals. Calls, expressions, comments and statements
    // are rejected, so reference files cannot supply executable Lua to the output.
    private sealed class LiteralTable : Dictionary<string, object>
    {
        public (int Start, int End)? UsedSpan { get; set; }
        public LiteralTable? Child(string key) => TryGetValue(key, out var v) ? v as LiteralTable : null;
        public bool Has(params string[] keys) => keys.All(ContainsKey);
        public bool IsTrue(string key) => TryGetValue(key, out var v) && v is string s && s == "true";
        public bool ScalarInt(string key, out int value)
        {
            value = 0;
            return TryGetValue(key, out var v) && v is string s &&
                int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }
        public bool SameAs(LiteralTable other) => Count == other.Count && this.All(pair =>
            other.TryGetValue(pair.Key, out var v) && (pair.Value is LiteralTable t && v is LiteralTable u
                ? t.SameAs(u) : SameScalar(pair.Value, v)));
        private static bool SameScalar(object a, object b) => Equals(a, b) ||
            a is string x && b is string y &&
            decimal.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var dx) &&
            decimal.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out var dy) && dx == dy;
    }

    private sealed class LiteralReader(string text, int position)
    {
        public int Position { get; private set; } = position;
        private int _values;
        private static readonly Regex Number = new(@"\G[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?", RegexOptions.CultureInvariant);
        private static readonly Regex Name = new(@"\G[A-Za-z_][A-Za-z_0-9]*", RegexOptions.CultureInvariant);
        private void Space() { while (Position < text.Length && char.IsWhiteSpace(text[Position])) Position++; }
        private bool Eat(char c) { Space(); if (Position < text.Length && text[Position] == c) { Position++; return true; } return false; }
        private void Require(char c) { if (!Eat(c)) throw new InvalidDataException("Cú pháp bảng công nghệ không được hỗ trợ."); }
        private string Match(Regex regex)
        {
            var m = regex.Match(text, Position);
            if (!m.Success) throw new InvalidDataException("Giá trị công nghệ không được hỗ trợ.");
            Position += m.Length;
            return m.Value;
        }
        public LiteralTable ReadTable(int depth = 0)
        {
            if (depth > 32) throw new InvalidDataException("Bảng công nghệ quá sâu.");
            Require('{');
            var result = new LiteralTable();
            int sequence = 1;
            if (Eat('}')) return result;
            while (true)
            {
                if (++_values > 50000) throw new InvalidDataException("Bảng công nghệ quá lớn.");
                Space();
                string key;
                int saved = Position;
                // A numeric key is written [n]. Long strings start with [[ or [=[.
                if (Position < text.Length && text[Position] == '[' &&
                    Position + 1 < text.Length && char.IsAsciiDigit(text[Position + 1]))
                {
                    Position++;
                    key = Match(Number);
                    Require(']'); Require('=');
                }
                else
                {
                    var name = Name.Match(text, Position);
                    if (name.Success)
                    {
                        Position += name.Length;
                        if (Eat('=')) key = name.Value;
                        else { Position = saved; key = (sequence++).ToString(CultureInfo.InvariantCulture); }
                    }
                    else key = (sequence++).ToString(CultureInfo.InvariantCulture);
                }
                Space();
                int valueStart = Position;
                object value = ReadValue(depth + 1);
                if (depth == 0 && key == "IsUsed" && value is string s && s is "true" or "false")
                    result.UsedSpan = (valueStart, Position);
                if (!result.TryAdd(key, value)) throw new InvalidDataException("Trùng trường công nghệ.");
                if (Eat('}')) break;
                if (!Eat(',') && !Eat(';')) throw new InvalidDataException("Thiếu dấu phân cách công nghệ.");
                if (Eat('}')) break;
            }
            return result;
        }
        private object ReadValue(int depth)
        {
            Space();
            if (Position >= text.Length) throw new InvalidDataException("Thiếu giá trị công nghệ.");
            char c = text[Position];
            if (c == '{') return ReadTable(depth);
            int start = Position;
            if (c is '\'' or '"')
            {
                Position++;
                while (Position < text.Length)
                {
                    char ch = text[Position++];
                    if (ch == '\\') { if (Position >= text.Length) break; Position++; }
                    else if (ch == c) return text[start..Position];
                    else if (ch is '\r' or '\n') break;
                }
                throw new InvalidDataException("Chuỗi công nghệ không hợp lệ.");
            }
            if (c == '[')
            {
                int p = Position + 1;
                while (p < text.Length && text[p] == '=') p++;
                if (p >= text.Length || text[p] != '[') throw new InvalidDataException("Chuỗi công nghệ không hợp lệ.");
                string end = "]" + new string('=', p - Position - 1) + "]";
                int close = text.IndexOf(end, p + 1, StringComparison.Ordinal);
                if (close < 0) throw new InvalidDataException("Chuỗi công nghệ không hợp lệ.");
                Position = close + end.Length;
                return text[start..Position];
            }
            if (char.IsAsciiDigit(c) || c is '+' or '-' or '.') return Match(Number);
            string word = Match(Name);
            if (word is not ("true" or "false" or "nil")) throw new InvalidDataException("Không chấp nhận biểu thức trong công nghệ.");
            return word;
        }
    }
}

public sealed class NcexTechnologyProfile
{
    internal NcexTechnologyTemplate Template { get; }
    public int CutLayer { get; }
    public int? MarkLayer { get; }
    internal NcexTechnologyProfile(NcexTechnologyTemplate template, int cut, int? mark)
        => (Template, CutLayer, MarkLayer) = (template, cut, mark);
    internal int Map(int role) => role switch
    {
        0 => CutLayer,
        1 => MarkLayer ?? throw new InvalidDataException("Chưa chọn lớp công nghệ cho khắc."),
        _ => throw new InvalidDataException("Vai trò lớp NCEX không hợp lệ.")
    };
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace frm_cleanup.Core;

internal enum SizeOp { Eq, Gt, Gte, Lt, Lte }
internal enum AgeOp { NewerThan, OlderThan }

internal sealed class QuickSearchQuery
{
    public List<string> PositiveTerms { get; } = new();
    public List<string> NegativeTerms { get; } = new();
    public List<string> IncludeExts { get; } = new();
    public List<string> ExcludeExts { get; } = new();
    public List<string> IncludePaths { get; } = new();
    public List<string> ExcludePaths { get; } = new();
    public List<(SizeOp Op, long Bytes)> SizeFilters { get; } = new();
    public List<(AgeOp Op, DateTime CutoffUtc)> ModifiedFilters { get; } = new();
    public List<Regex> IncludeRegexes { get; } = new();
    public List<Regex> ExcludeRegexes { get; } = new();
    public List<string> IncludeContents { get; } = new();
    public List<string> ExcludeContents { get; } = new();
    public bool? RequireFolder { get; private set; }

    public bool HasAdvancedOperators =>
        NegativeTerms.Count > 0 ||
        IncludeExts.Count > 0 ||
        ExcludeExts.Count > 0 ||
        IncludePaths.Count > 0 ||
        ExcludePaths.Count > 0 ||
        SizeFilters.Count > 0 ||
        ModifiedFilters.Count > 0 ||
        IncludeRegexes.Count > 0 ||
        ExcludeRegexes.Count > 0 ||
        IncludeContents.Count > 0 ||
        ExcludeContents.Count > 0 ||
        RequireFolder.HasValue;

    public string PlainTermsForEverything => string.Join(" ", PositiveTerms);

    /// <summary>Chuyển các toán tử cơ bản sang cú pháp es.exe (Everything) để không bị cắt mất kết quả trước khi RankAndFilter lọc lại.</summary>
    public string ToEverythingQuery()
    {
        var parts = new List<string>();
        foreach (var t in PositiveTerms)
            parts.Add(t.Contains(' ') ? $"\"{t}\"" : t);
        if (IncludeExts.Count > 0)
            parts.Add("ext:" + string.Join(";", IncludeExts.Select(e => e.TrimStart('.'))));
        if (RequireFolder == true) parts.Add("folder:");
        else if (RequireFolder == false) parts.Add("file:");
        foreach (var p in IncludePaths)
            parts.Add("path:" + (p.Contains(' ') ? $"\"{p}\"" : p));
        foreach (var neg in NegativeTerms)
            parts.Add("!" + (neg.Contains(' ') ? $"\"{neg}\"" : neg));
        return string.Join(" ", parts);
    }

    public static QuickSearchQuery Parse(string rawQuery)
    {
        var q = new QuickSearchQuery();
        if (string.IsNullOrWhiteSpace(rawQuery)) return q;

        foreach (var rawToken in Tokenize(rawQuery))
        {
            if (string.IsNullOrWhiteSpace(rawToken)) continue;

            bool negated = rawToken.StartsWith('-') && rawToken.Length > 1;
            string token = negated ? rawToken[1..] : rawToken;

            if (TrySplitOperator(token, out string op, out string val))
            {
                switch (op)
                {
                    case "ext":
                        foreach (var ext in val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            string norm = ext.StartsWith('.') ? ext.ToLowerInvariant() : "." + ext.ToLowerInvariant();
                            if (negated) q.ExcludeExts.Add(norm);
                            else q.IncludeExts.Add(norm);
                        }
                        continue;

                    case "in":
                    case "path":
                        string normPath = val.Replace('/', '\\').Trim();
                        if (normPath.Length > 0)
                        {
                            if (negated) q.ExcludePaths.Add(normPath);
                            else q.IncludePaths.Add(normPath);
                        }
                        continue;

                    case "size":
                        if (TryParseSizeFilter(val, out var sizeFilter))
                        {
                            q.SizeFilters.Add(sizeFilter);
                        }
                        continue;

                    case "modified":
                    case "mod":
                    case "date":
                        if (TryParseModifiedFilter(val, out var modFilter))
                        {
                            q.ModifiedFilters.Add(modFilter);
                        }
                        continue;

                    case "type":
                        string t = val.ToLowerInvariant();
                        if (t is "folder" or "dir" or "directory")
                            q.RequireFolder = !negated;
                        else if (t is "file")
                            q.RequireFolder = negated;
                        continue;

                    case "re":
                    case "regex":
                        try
                        {
                            var rx = new Regex(val, RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));
                            if (negated) q.ExcludeRegexes.Add(rx);
                            else q.IncludeRegexes.Add(rx);
                        }
                        catch { }
                        continue;

                    case "content":
                    case "text":
                        if (!string.IsNullOrEmpty(val))
                        {
                            if (negated) q.ExcludeContents.Add(val);
                            else q.IncludeContents.Add(val);
                        }
                        continue;
                }
            }

            if (negated) q.NegativeTerms.Add(token);
            else q.PositiveTerms.Add(token);
        }

        return q;
    }

    public bool TryMatchAndScore(QuickSearchResult item, out int score)
    {
        score = 0;

        if (RequireFolder.HasValue && item.IsFolder != RequireFolder.Value)
            return false;

        if (IncludeExts.Count > 0)
        {
            if (item.IsFolder) return false;
            string ext = Path.GetExtension(item.Name);
            if (!IncludeExts.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase)))
                return false;
        }

        if (ExcludeExts.Count > 0 && !item.IsFolder)
        {
            string ext = Path.GetExtension(item.Name);
            if (ExcludeExts.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase)))
                return false;
        }

        foreach (var incPath in IncludePaths)
        {
            if (item.Path.IndexOf(incPath, StringComparison.OrdinalIgnoreCase) < 0)
                return false;
        }

        foreach (var excPath in ExcludePaths)
        {
            if (item.Path.IndexOf(excPath, StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
        }

        if (SizeFilters.Count > 0)
        {
            if (item.IsFolder || item.Size < 0) return false;
            foreach (var (op, bytes) in SizeFilters)
            {
                bool ok = op switch
                {
                    SizeOp.Gt => item.Size > bytes,
                    SizeOp.Gte => item.Size >= bytes,
                    SizeOp.Lt => item.Size < bytes,
                    SizeOp.Lte => item.Size <= bytes,
                    SizeOp.Eq => item.Size == bytes,
                    _ => true,
                };
                if (!ok) return false;
            }
        }

        if (ModifiedFilters.Count > 0)
        {
            if (item.LastWriteTimeUtc == default) return false;
            foreach (var (op, cutoff) in ModifiedFilters)
            {
                bool ok = op == AgeOp.NewerThan
                    ? item.LastWriteTimeUtc >= cutoff
                    : item.LastWriteTimeUtc <= cutoff;
                if (!ok) return false;
            }
        }

        foreach (var rx in ExcludeRegexes)
        {
            try
            {
                if (rx.IsMatch(item.Name) || rx.IsMatch(item.Path)) return false;
            }
            catch { return false; }
        }

        foreach (var rx in IncludeRegexes)
        {
            try
            {
                if (rx.IsMatch(item.Name)) score += 300;
                else if (rx.IsMatch(item.Path)) score += 120;
                else return false;
            }
            catch { return false; }
        }

        foreach (var neg in NegativeTerms)
        {
            if (item.Name.IndexOf(neg, StringComparison.OrdinalIgnoreCase) >= 0 ||
                item.Path.IndexOf(neg, StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
        }

        if (PositiveTerms.Count == 0)
        {
            score += item.IsFolder ? 10 : 20;
        }
        else
        {
            int totalTermScore = 0;
            foreach (var term in PositiveTerms)
            {
                int termScore = ScoreTerm(item.Name, item.Path, term);
                if (termScore <= 0) return false;
                totalTermScore += termScore;
            }

            // Nhẹ tay ưu tiên tên ngắn (khớp cô đọng) và thư mục/file mới sửa gần đây
            int lengthBonus = Math.Max(0, 60 - item.Name.Length);
            score += totalTermScore + lengthBonus;
        }

        if (IncludeContents.Count > 0 || ExcludeContents.Count > 0)
        {
            if (item.IsFolder)
                return IncludeContents.Count == 0;

            if (!MatchFileContent(item.Path, item.Size, IncludeContents, ExcludeContents))
                return false;

            if (IncludeContents.Count > 0)
                score += 200;
        }

        return true;
    }

    private static int ScoreTerm(string name, string fullPath, string term)
    {
        if (string.Equals(name, term, StringComparison.OrdinalIgnoreCase))
            return 1000;

        string nameNoExt = Path.GetFileNameWithoutExtension(name);
        if (string.Equals(nameNoExt, term, StringComparison.OrdinalIgnoreCase))
            return 900;

        if (name.StartsWith(term, StringComparison.OrdinalIgnoreCase))
            return 650;

        int nameIdx = name.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        if (nameIdx >= 0)
        {
            bool wordBoundary = nameIdx == 0 || !char.IsLetterOrDigit(name[nameIdx - 1]) ||
                                (char.IsLower(name[nameIdx - 1]) && char.IsUpper(name[nameIdx]));
            return wordBoundary ? 450 : 280;
        }

        if (fullPath.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
            return 130;

        // Fuzzy subsequence match trên Name (chỉ áp dụng cho term >= 3 ký tự để tránh nhiễu)
        if (term.Length >= 3)
        {
            int fuzzy = FuzzySubsequenceScore(name, term);
            if (fuzzy > 0) return fuzzy;
        }

        return 0;
    }

    private static int FuzzySubsequenceScore(string text, string pattern)
    {
        int pIdx = 0;
        int consecutive = 0;
        int maxConsecutive = 0;
        int gaps = 0;
        int prevMatch = -1;

        for (int i = 0; i < text.Length && pIdx < pattern.Length; i++)
        {
            if (char.ToUpperInvariant(text[i]) == char.ToUpperInvariant(pattern[pIdx]))
            {
                if (prevMatch == i - 1) consecutive++;
                else
                {
                    if (prevMatch >= 0) gaps += (i - prevMatch - 1);
                    consecutive = 1;
                }
                if (consecutive > maxConsecutive) maxConsecutive = consecutive;
                prevMatch = i;
                pIdx++;
            }
        }

        if (pIdx < pattern.Length) return 0;
        // Quá thưa thì bỏ qua để tránh kết quả rác
        if (gaps > pattern.Length * 3) return 0;

        return Math.Max(40, 120 + maxConsecutive * 15 - gaps * 5);
    }

    private static List<string> Tokenize(string input)
    {
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }
            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0) tokens.Add(current.ToString());
        return tokens;
    }

    private static bool TrySplitOperator(string token, out string op, out string val)
    {
        int colon = token.IndexOf(':');
        if (colon <= 0 || colon >= token.Length - 1)
        {
            op = "";
            val = "";
            return false;
        }

        op = token[..colon].ToLowerInvariant();
        val = token[(colon + 1)..];
        return op is "ext" or "in" or "path" or "size" or "modified" or "mod" or "date" or "type" or "re" or "regex" or "content" or "text";
    }

    private const long MaxContentScanBytes = 5L * 1024 * 1024;

    private static bool MatchFileContent(string path, long knownSize, List<string> includes, List<string> excludes)
    {
        try
        {
            if (knownSize > MaxContentScanBytes) return includes.Count == 0;
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length == 0 || fi.Length > MaxContentScanBytes)
                return includes.Count == 0;

            // Kiểm tra nhanh 4KB đầu xem có byte NUL (\0) không để bỏ qua file nhị phân
            using (var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                byte[] buf = new byte[Math.Min(4096, (int)fi.Length)];
                int read = probe.Read(buf, 0, buf.Length);
                for (int i = 0; i < read; i++)
                {
                    if (buf[i] == 0) return includes.Count == 0;
                }
            }

            bool[] foundInc = new bool[includes.Count];
            int remainingInc = includes.Count;

            using var sr = new StreamReader(path, detectEncodingFromByteOrderMarks: true);
            string? line;
            while ((line = sr.ReadLine()) != null)
            {
                foreach (var exc in excludes)
                {
                    if (line.IndexOf(exc, StringComparison.OrdinalIgnoreCase) >= 0)
                        return false;
                }

                for (int i = 0; i < includes.Count; i++)
                {
                    if (!foundInc[i] && line.IndexOf(includes[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        foundInc[i] = true;
                        remainingInc--;
                    }
                }

                if (remainingInc == 0 && excludes.Count == 0)
                    return true;
            }

            return remainingInc == 0;
        }
        catch
        {
            return includes.Count == 0;
        }
    }

    private static bool TryParseSizeFilter(string raw, out (SizeOp Op, long Bytes) filter)
    {
        filter = default;
        string s = raw.Trim().ToLowerInvariant();
        SizeOp op = SizeOp.Gte;

        if (s.StartsWith(">=")) { op = SizeOp.Gte; s = s[2..]; }
        else if (s.StartsWith("<=")) { op = SizeOp.Lte; s = s[2..]; }
        else if (s.StartsWith('>')) { op = SizeOp.Gt; s = s[1..]; }
        else if (s.StartsWith('<')) { op = SizeOp.Lt; s = s[1..]; }
        else if (s.StartsWith('=')) { op = SizeOp.Eq; s = s[1..]; }

        s = s.Trim();
        long multiplier = 1;
        if (s.EndsWith("tb")) { multiplier = 1024L * 1024 * 1024 * 1024; s = s[..^2]; }
        else if (s.EndsWith("gb")) { multiplier = 1024L * 1024 * 1024; s = s[..^2]; }
        else if (s.EndsWith("mb")) { multiplier = 1024L * 1024; s = s[..^2]; }
        else if (s.EndsWith("kb")) { multiplier = 1024L; s = s[..^2]; }
        else if (s.EndsWith('b')) { multiplier = 1; s = s[..^1]; }

        if (!double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double num) || num < 0)
            return false;

        filter = (op, (long)(num * multiplier));
        return true;
    }

    private static bool TryParseModifiedFilter(string raw, out (AgeOp Op, DateTime CutoffUtc) filter)
    {
        filter = default;
        string s = raw.Trim().ToLowerInvariant();
        DateTime now = DateTime.UtcNow;

        if (s == "today")
        {
            filter = (AgeOp.NewerThan, DateTime.Today.ToUniversalTime());
            return true;
        }
        if (s == "yesterday")
        {
            filter = (AgeOp.NewerThan, DateTime.Today.AddDays(-1).ToUniversalTime());
            return true;
        }

        AgeOp op = AgeOp.NewerThan;
        if (s.StartsWith(">=")) { op = AgeOp.OlderThan; s = s[2..]; }
        else if (s.StartsWith("<=")) { op = AgeOp.NewerThan; s = s[2..]; }
        else if (s.StartsWith('>')) { op = AgeOp.OlderThan; s = s[1..]; }
        else if (s.StartsWith('<')) { op = AgeOp.NewerThan; s = s[1..]; }

        s = s.Trim();
        if (DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var exactDate))
        {
            // Với ngày cụ thể: >2026-01-01 nghĩa là mới hơn ngày đó; <2026-01-01 nghĩa là cũ hơn ngày đó
            bool explicitGt = raw.Trim().StartsWith('>');
            filter = (explicitGt ? AgeOp.NewerThan : AgeOp.OlderThan, exactDate.ToUniversalTime());
            return true;
        }

        TimeSpan span;
        if (s.EndsWith("mo") && double.TryParse(s[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out double months))
            span = TimeSpan.FromDays(months * 30);
        else if (s.EndsWith('y') && double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double years))
            span = TimeSpan.FromDays(years * 365);
        else if (s.EndsWith('w') && double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double weeks))
            span = TimeSpan.FromDays(weeks * 7);
        else if (s.EndsWith('d') && double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double days))
            span = TimeSpan.FromDays(days);
        else if (s.EndsWith('h') && double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double hours))
            span = TimeSpan.FromHours(hours);
        else if (s.EndsWith('m') && double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double mins))
            span = TimeSpan.FromMinutes(mins);
        else
            return false;

        filter = (op, now - span);
        return true;
    }
}

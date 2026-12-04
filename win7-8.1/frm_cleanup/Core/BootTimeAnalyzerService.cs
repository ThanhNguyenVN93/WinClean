using frm_cleanup.UI;
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Threading.Tasks;
using System.Xml;

namespace frm_cleanup.Core;

public readonly record struct BootRecord(DateTime BootTimeUtc, double TotalBootSeconds, double MainPathSeconds, double BootPostBootSeconds);

public static class BootTimeAnalyzerService
{
    private const string LogName = "Microsoft-Windows-Diagnostics-Performance/Operational";

    public static Task<(bool Available, List<BootRecord> Records, string Error)> GetBootHistoryAsync(int maxRecords = 20)
    {
        return Task.Run(() =>
        {
            var records = new List<BootRecord>();
            try
            {
                var query = new EventLogQuery(LogName, PathType.LogName, "*[System[(EventID=100)]]")
                {
                    ReverseDirection = true
                };
                using var reader = new EventLogReader(query);

                EventRecord? rec;
                int count = 0;
                while (count < maxRecords && (rec = reader.ReadEvent()) != null)
                {
                    using (rec)
                    {
                        try
                        {
                            var doc = new XmlDocument();
                            doc.LoadXml(rec.ToXml());
                            var nsmgr = new XmlNamespaceManager(doc.NameTable);
                            nsmgr.AddNamespace("e", "http://schemas.microsoft.com/win/2004/08/events/event");

                            double GetMs(string name)
                            {
                                var node = doc.SelectSingleNode($"//e:Data[@Name='{name}']", nsmgr);
                                return node != null && double.TryParse(node.InnerText, out var v) ? v : 0;
                            }

                            double bootMs = GetMs("BootTime");
                            double mainPathMs = GetMs("MainPathBootTime");
                            double postBootMs = GetMs("BootPostBootTime");

                            if (bootMs > 0 && rec.TimeCreated.HasValue)
                            {
                                records.Add(new BootRecord(
                                    rec.TimeCreated.Value.ToUniversalTime(),
                                    bootMs / 1000.0,
                                    mainPathMs / 1000.0,
                                    postBootMs / 1000.0));
                                count++;
                            }
                        }
                        catch { }
                    }
                }

                return (true, records, "");
            }
            catch (EventLogNotFoundException)
            {
                return (false, records, Strings.T(
                    "Không tìm thấy Event Log 'Diagnostics-Performance'. Log này cần được Windows bật sẵn.",
                    "'Diagnostics-Performance' event log was not found. This log must be enabled by Windows."));
            }
            catch (UnauthorizedAccessException)
            {
                return (false, records, Strings.T(
                    "Không có quyền đọc Event Log. Hãy chạy ứng dụng với quyền Administrator.",
                    "Access to the event log was denied. Please run the app as Administrator."));
            }
            catch (Exception ex)
            {
                return (false, records, ex.Message);
            }
        });
    }

    public static (double AvgSeconds, double BestSeconds, double WorstSeconds) Summarize(List<BootRecord> records)
    {
        if (records.Count == 0) return (0, 0, 0);
        var times = records.Select(r => r.TotalBootSeconds).ToList();
        return (times.Average(), times.Min(), times.Max());
    }
}

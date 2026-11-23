using System.Globalization;
using System.Text.RegularExpressions;

namespace Cratebase.Import;

public sealed record RecentTraktorHistory(string Path,string Name,string Version,DateTime ModifiedUtc,DateOnly SessionDate,int? DateDistance,string Hint);
public static class RecentTraktorHistories
{
    public static IReadOnlyList<RecentTraktorHistory> Find(IEnumerable<string> folders,int limit,string? recording,CancellationToken ct=default)
    {
        if(limit is not (10 or 20))throw new ArgumentException("Bitte 10 oder 20 Historys wählen.");
        var candidates=new Dictionary<string,FileInfo>(StringComparer.OrdinalIgnoreCase);
        foreach(var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            try{foreach(var file in new DirectoryInfo(folder).EnumerateFiles("*.nml")){ct.ThrowIfCancellationRequested();candidates[file.FullName]=file;}}
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        var recordingDate=NameDate(recording??"");var recordingHint=recordingDate.HasValue?"Aufnahmedatum aus Dateiname":"Dateidatum der Aufnahme";
        if(recordingDate==null&&!string.IsNullOrWhiteSpace(recording)&&File.Exists(recording))recordingDate=DateOnly.FromDateTime(File.GetLastWriteTime(recording));
        // Metadata-only shortlist first; never hash/read every history across all installed versions.
        var rows=new List<RecentTraktorHistory>();var hashes=new HashSet<string>(StringComparer.Ordinal);
        foreach(var file in candidates.Values.OrderByDescending(f=>f.LastWriteTimeUtc))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var input=file.OpenRead();var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input));if(!hashes.Add(hash))continue;
                var explicitDate=NameDate(file.Name);var date=explicitDate??DateOnly.FromDateTime(file.LastWriteTime);
                int? distance=recordingDate.HasValue?Math.Abs(date.DayNumber-recordingDate.Value.DayNumber):null;
                var hint=distance==null?"Keine Aufnahme für Datumsvergleich gewählt":distance==0?"Gleicher Kalendertag – Kandidat, noch kein Audio-Nachweis":$"{distance} Tag(e) Abstand – noch kein Audio-Nachweis";
                if(distance!=null)hint+=" · "+recordingHint;
                if(explicitDate==null)hint+=" · History-Datum aus Dateiänderung";
                rows.Add(new(file.FullName,file.Name,Directory.GetParent(file.DirectoryName!)?.Name??"Traktor",file.LastWriteTimeUtc,date,distance,hint));
                if(rows.Count==limit)break;
            }
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return rows.OrderBy(r=>r.DateDistance??int.MaxValue).ThenByDescending(r=>r.ModifiedUtc).ToArray();
    }
    public static DateOnly? NameDate(string path)
    {
        var name=Path.GetFileNameWithoutExtension(path);
        var match=Regex.Match(name,@"(?<!\d)(20\d{2})[-_y.]?(0[1-9]|1[0-2])[-_m.]?(0[1-9]|[12]\d|3[01])(?:d|\D|$)",RegexOptions.IgnoreCase);
        if(!match.Success)return null;
        return DateOnly.TryParseExact(match.Groups[1].Value+match.Groups[2].Value+match.Groups[3].Value,"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)?date:null;
    }
}

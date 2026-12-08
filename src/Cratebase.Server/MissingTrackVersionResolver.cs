using System.Security.Cryptography;
using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;
using Cratebase.Server;

namespace Cratebase.Server;

public sealed record MissingVersionResult(Track? Track,string Message);

/// <summary>Read-only recovery to an existing entry of the selected version.
/// Never relinks, copies, merges, retags or replaces an ambiguous catalog entry.</summary>
public class MissingTrackVersionResolver(ILibraryQuery query,ILibraryRootRepository roots)
{
    public async Task<MissingVersionResult> FindAsync(Track missing,TrackQuery scope,CancellationToken ct=default,bool allowRelocated=false)
    {
        if(allowRelocated&&!await query.MatchesAsync(scope,missing.Id,ct))return new(null,"Ausgewählter Eintrag entspricht nicht mehr der Quelle/den Filtern.");
        if(string.IsNullOrWhiteSpace(missing.Title)||string.IsNullOrWhiteSpace(missing.Artist)||missing.DurationMs<=0)
            return new(null,"Keine eindeutigen Versionsmetadaten zum Wiederfinden.");
        var rows=await query.QueryAsync(new(new(LibraryTargetKind.Collection,"Gesamte Collection"),Limit:50,
            Filters:[new("title",MetadataOperator.Equals,missing.Title),new("artist",MetadataOperator.Equals,missing.Artist)]),ct);
        if(rows.Count>=50)return new(null,"Zu viele mögliche Versions-Einträge; keine automatische Auswahl.");
        var allRoots=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);var found=new List<(Track Track,string? AudioFingerprint)>();
        foreach(var candidate in rows)
        {
            ct.ThrowIfCancellationRequested();
            if(candidate.Id==missing.Id||!PlaybackIdentity.Same(missing,candidate)||!allowRelocated&&!await query.MatchesAsync(scope,candidate.Id,ct))continue;
            if(!string.IsNullOrWhiteSpace(missing.Format)&&!string.Equals(missing.Format,candidate.Format,StringComparison.OrdinalIgnoreCase))continue;
            if(!string.IsNullOrWhiteSpace(missing.ContentHash)&&!string.IsNullOrWhiteSpace(candidate.ContentHash)&&!string.Equals(missing.ContentHash,candidate.ContentHash,StringComparison.OrdinalIgnoreCase))continue;
            if(string.IsNullOrWhiteSpace(missing.ContentHash)&&missing.FileSizeBytes>0&&candidate.FileSizeBytes>0&&missing.FileSizeBytes!=candidate.FileSizeBytes)continue;
            if(!allRoots.TryGetValue(candidate.LibraryRootId,out var root))continue;
            try
            {
                var path=LibraryServer.ContainedPath(root.Path,candidate.RelativePath);
                await using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,65536,true);
                if(!string.IsNullOrWhiteSpace(missing.ContentHash))
                {
                    var hash=Convert.ToHexString(await SHA256.HashDataAsync(input,ct));
                    if(!string.Equals(hash,missing.ContentHash,StringComparison.OrdinalIgnoreCase))continue;
                    return new(candidate,"Datei anhand ihres SHA-256-Fingerabdrucks wiedergefunden: "+path);
                }
                string? audioFingerprint=null;
                if(string.Equals(candidate.Format,"flac",StringComparison.OrdinalIgnoreCase)&&input.Length>=42)
                {
                    var header=new byte[42];await input.ReadExactlyAsync(header,ct);
                    // FLAC STREAMINFO: MD5 of unencoded PCM (RFC 9639), not tag bytes.
                    if(header.AsSpan(0,4).SequenceEqual("fLaC"u8)&&(header[4]&127)==0&&header[5]==0&&header[6]==0&&header[7]==34&&header.Skip(26).Any(b=>b!=0))
                        audioFingerprint=Convert.ToHexString(header.AsSpan(18,8))+":"+Convert.ToHexString(header.AsSpan(26,16));
                }
                found.Add((candidate,audioFingerprint));
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){}
        }
        if(found.Count==1)return new(found[0].Track,"Eindeutiger erreichbarer Versions-Eintrag: "+found[0].Track.RelativePath);
        if(found.Count>1&&found.All(f=>f.AudioFingerprint!=null)&&found.Select(f=>f.AudioFingerprint).Distinct().Count()==1)
        {
            var selected=found.OrderByDescending(f=>CommonPrefix(missing.RelativePath,f.Track.RelativePath)).ThenBy(f=>f.Track.Id).First().Track;
            return new(selected,"Mehrere Kopien mit identischem FLAC-Audio-Fingerabdruck; verwendet: "+selected.RelativePath);
        }
        return new(null,found.Count>1?"Mehrere erreichbare Versions-Einträge passen; keine automatische Auswahl.":"Kein eindeutiger erreichbarer Versions-Eintrag innerhalb dieser Quelle und Filter.");
    }
    private static int CommonPrefix(string a,string b){var first=a.Replace('\\','/').Split('/');var second=b.Replace('\\','/').Split('/');return first.Zip(second).TakeWhile(p=>string.Equals(p.First,p.Second,StringComparison.OrdinalIgnoreCase)).Count();}
}

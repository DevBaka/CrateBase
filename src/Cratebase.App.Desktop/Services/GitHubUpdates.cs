using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Cratebase.App.Desktop.Services;

public sealed record DesktopRelease(string Tag,string Name,string Build,Uri Download,long Size,string Sha256,string Notes);
public sealed class GitHubUpdates(HttpClient http)
{
 public const string Repository="DevBaka/CrateBase";
 public const string ReleasesPage="https://github.com/"+Repository+"/releases";
 public static string? ReadBuild(string directory){try{using var json=JsonDocument.Parse(File.ReadAllText(Path.Combine(directory,"cratebase-build.json")));var build=json.RootElement.GetProperty("build").GetString();return ValidBuild(build)?build:null;}catch(Exception ex) when(ex is IOException or JsonException or KeyNotFoundException){return null;}}
 private static bool ValidBuild(string? value)=>DateTime.TryParseExact(value,"yyyyMMdd-HHmmss",CultureInfo.InvariantCulture,DateTimeStyles.None,out _);
 public static bool Newer(string candidate,string? current)=>ValidBuild(candidate)&&(current==null||!ValidBuild(current)||string.CompareOrdinal(candidate,current)>0);
 public async Task<DesktopRelease?> CheckAsync(CancellationToken ct)
 {
  using var request=new HttpRequestMessage(HttpMethod.Get,"https://api.github.com/repos/"+Repository+"/releases/latest");request.Headers.UserAgent.ParseAdd("Cratebase-Desktop-Updater/1.0");request.Headers.Accept.ParseAdd("application/vnd.github+json");
  using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
  if(response.StatusCode==HttpStatusCode.NotFound)return null;
  if(response.StatusCode==HttpStatusCode.Forbidden||response.StatusCode==(HttpStatusCode)429)throw new IOException("GitHub begrenzt die Anfragen. Bitte später erneut prüfen.");
  response.EnsureSuccessStatusCode();if(response.Content.Headers.ContentLength>2_000_000)throw new IOException("Release-Daten zu groß.");
  await using var stream=await response.Content.ReadAsStreamAsync(ct);using var limited=new MemoryStream();var buffer=new byte[16384];int count;
  while((count=await stream.ReadAsync(buffer,ct))>0){if(limited.Length+count>2_000_000)throw new IOException("Release-Daten zu groß.");limited.Write(buffer,0,count);}
  using var json=JsonDocument.Parse(limited.ToArray());return Parse(json.RootElement);
 }
 public static DesktopRelease? Parse(JsonElement release)
 {
  if(release.GetProperty("draft").GetBoolean()||release.GetProperty("prerelease").GetBoolean())return null;
  var matches=new List<DesktopRelease>();
  foreach(var asset in release.GetProperty("assets").EnumerateArray()){
   var name=asset.GetProperty("name").GetString()??"";var match=Regex.Match(name,@"^Cratebase-Windows-(\d{8}-\d{6})\.zip$");if(!match.Success||!ValidBuild(match.Groups[1].Value))continue;
   var url=new Uri(asset.GetProperty("browser_download_url").GetString()!);if(url.Scheme!="https"||url.Host!="github.com"||!url.AbsolutePath.StartsWith("/"+Repository+"/releases/download/",StringComparison.OrdinalIgnoreCase)||!url.AbsolutePath.EndsWith("/"+name,StringComparison.Ordinal))throw new IOException("Unzulässige Update-Adresse.");
   var digest=asset.TryGetProperty("digest",out var hash)?hash.GetString():null;if(digest==null||!Regex.IsMatch(digest,@"^sha256:[0-9a-fA-F]{64}$"))throw new IOException("GitHub liefert keine SHA-256-Prüfsumme für das Windows-Paket. Paket erneut als Release-Datei hochladen.");
   var size=asset.GetProperty("size").GetInt64();if(size<=0||size>1_000_000_000)throw new IOException("Unzulässige Update-Größe.");
   matches.Add(new(release.GetProperty("tag_name").GetString()??name,name,match.Groups[1].Value,url,size,digest[7..],release.TryGetProperty("body",out var body)?body.GetString()??"":""));
  }
  return matches.OrderByDescending(r=>r.Build,StringComparer.Ordinal).FirstOrDefault();
 }
 public async Task<string> DownloadAsync(DesktopRelease release,string staging,IProgress<int>? progress,CancellationToken ct)
 {
  Directory.CreateDirectory(staging);var zip=Path.Combine(staging,"update.zip");
  using(var response=await http.GetAsync(release.Download,HttpCompletionOption.ResponseHeadersRead,ct)){
   response.EnsureSuccessStatusCode();if(response.RequestMessage?.RequestUri?.Scheme!="https")throw new IOException("Unsicherer Download-Umweg.");
   await using var input=await response.Content.ReadAsStreamAsync(ct);await using var output=new FileStream(zip,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);var buffer=new byte[65536];long total=0;int last=-1;
   using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);int count;
   while((count=await input.ReadAsync(buffer,ct))>0){total+=count;if(total>release.Size)throw new IOException("Download ist größer als angekündigt.");hash.AppendData(buffer,0,count);await output.WriteAsync(buffer.AsMemory(0,count),ct);var percent=(int)(total*100/release.Size);if(percent!=last){progress?.Report(percent);last=percent;}}
   if(total!=release.Size||!Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256,StringComparison.OrdinalIgnoreCase))throw new IOException("Update-Prüfsumme stimmt nicht. Installation abgebrochen.");
  }
  ct.ThrowIfCancellationRequested();return await Task.Run(()=>Extract(zip,Path.Combine(staging,"package"),release.Build,ct),ct);
 }
 public static string Extract(string zip,string destination,string expectedBuild,CancellationToken ct=default)
 {
  var root=Path.GetFullPath(destination)+Path.DirectorySeparatorChar;Directory.CreateDirectory(destination);using var archive=ZipFile.OpenRead(zip);long length=0;var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  if(archive.Entries.Count>15000)throw new IOException("Zu viele Paketdateien.");
  foreach(var entry in archive.Entries){ct.ThrowIfCancellationRequested();length+=entry.Length;if(length>3_000_000_000)throw new IOException("Entpacktes Paket zu groß.");
   var relative=entry.FullName.Replace('\\','/');var path=Path.GetFullPath(Path.Combine(destination,relative));
   if(relative.Contains(':')||!path.StartsWith(root,StringComparison.OrdinalIgnoreCase)||!seen.Add(path)||((entry.ExternalAttributes>>16)&0xf000)==0xa000)throw new IOException("Ungültiger Pfad im Update-Paket.");
   if(relative.EndsWith('/')){Directory.CreateDirectory(path);continue;}Directory.CreateDirectory(Path.GetDirectoryName(path)!);entry.ExtractToFile(path,false);
  }
  var installers=Directory.GetFiles(destination,"installer.bat",SearchOption.AllDirectories).Where(p=>File.Exists(Path.Combine(Path.GetDirectoryName(p)!,"scripts","install-cratebase.ps1"))).ToArray();if(installers.Length!=1)throw new IOException("Installer im Paket fehlt oder ist mehrdeutig.");
  var package=Path.GetDirectoryName(installers[0])!;using var manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(package,"payload","manifest.json")));
  if(manifest.RootElement.GetProperty("build").GetString()!=expectedBuild||ReadBuild(Path.Combine(package,"payload","desktop"))!=expectedBuild)throw new IOException("Paketversion stimmt nicht mit dem Release überein.");return package;
 }
}

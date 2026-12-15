using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cratebase.App.Desktop.Services;
internal static class GitHubUpdateChecks
{
 private sealed class Handler(Func<HttpRequestMessage,HttpResponseMessage> respond):HttpMessageHandler
 {protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){var response=respond(request);response.RequestMessage=request;return Task.FromResult(response);}}
 public static async Task RunAsync()
 {
  const string build="20261215-190000";var directory=Path.Combine(Path.GetTempPath(),"Cratebase-update-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
  var zip=Path.Combine(directory,"fixture.zip");using(var archive=ZipFile.Open(zip,ZipArchiveMode.Create)){
   void Add(string name,string content){using var writer=new StreamWriter(archive.CreateEntry("Cratebase/"+name).Open());writer.Write(content);}
   Add("installer.bat","fixture; never executed");Add("scripts/install-cratebase.ps1","fixture; never executed");Add("payload/manifest.json",JsonSerializer.Serialize(new{build}));Add("payload/desktop/cratebase-build.json",JsonSerializer.Serialize(new{build}));
  }
  var bytes=File.ReadAllBytes(zip);var digest=Convert.ToHexString(SHA256.HashData(bytes));
  var release=new{draft=false,prerelease=false,tag_name="v0.3.0",body="Update notes",assets=new[]{new{name="Cratebase-Windows-"+build+".zip",browser_download_url="https://github.com/DevBaka/CrateBase/releases/download/v0.3.0/Cratebase-Windows-"+build+".zip",size=bytes.Length,digest="sha256:"+digest}}};
  var json=JsonSerializer.Serialize(release);
  using var client=new HttpClient(new Handler(request=>{
   if(request.RequestUri!.Host=="api.github.com"){
    Check(request.Headers.UserAgent.Any(),"Update check identifies itself to GitHub");return new(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
   }
   return new(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)};
  }));
  var updater=new GitHubUpdates(client);var found=await updater.CheckAsync(default);Check(found?.Build==build,"Published Windows release is selected from GitHub metadata");
  Check(GitHubUpdates.Newer(build,"20261214-190000")&&!GitHubUpdates.Newer(build,build)&&!GitHubUpdates.Newer(build,"20261216-190000"),"Equal or older builds never become automatic update offers");
  var package=await updater.DownloadAsync(found!,Path.Combine(directory,"download"),null,default);Check(File.Exists(Path.Combine(package,"installer.bat")),"Verified download extracts the installer without executing it");
  await Refuses(()=>updater.DownloadAsync(found! with{Sha256=new string('0',64)},Path.Combine(directory,"bad-hash"),null,default),"Corrupted update bytes are refused before extraction");
  using var noReleaseClient=new HttpClient(new Handler(_=>new(HttpStatusCode.NotFound)));Check(await new GitHubUpdates(noReleaseClient).CheckAsync(default)==null,"Repository without a published release is handled normally");
  using var limited=new HttpClient(new Handler(_=>new(HttpStatusCode.Forbidden)));await Refuses(async()=>{await new GitHubUpdates(limited).CheckAsync(default);},"GitHub rate limits are reported without offering a package");
  using var missingDigest=JsonDocument.Parse(json.Replace("sha256:"+digest,""));await Refuses(()=>Task.FromResult(GitHubUpdates.Parse(missingDigest.RootElement)),"Missing digest cannot authorize an update");
  using var wrongHost=JsonDocument.Parse(json.Replace("https://github.com/","https://example.com/"));await Refuses(()=>Task.FromResult(GitHubUpdates.Parse(wrongHost.RootElement)),"Asset links outside the configured repository are refused");
  using var draft=JsonDocument.Parse(json.Replace("\"draft\":false","\"draft\":true"));Check(GitHubUpdates.Parse(draft.RootElement)==null,"Draft releases are never offered");
  var malicious=Path.Combine(directory,"traversal.zip");using(var archive=ZipFile.Open(malicious,ZipArchiveMode.Create)){using var writer=new StreamWriter(archive.CreateEntry("../outside.txt").Open());writer.Write("unsafe");}
  await Refuses(()=>Task.FromResult(GitHubUpdates.Extract(malicious,Path.Combine(directory,"traversal"),build)),"Archive traversal cannot write outside staging");Check(!File.Exists(Path.Combine(directory,"outside.txt")),"Traversal leaves the external target untouched");
  await Refuses(()=>Task.FromResult(GitHubUpdates.Extract(zip,Path.Combine(directory,"mismatch"),"20261216-190000")),"Package version must match the release asset build");
 }
 private static async Task Refuses(Func<Task> action,string message){try{await action();}catch(IOException){Check(true,message);return;}throw new Exception(message);}
 private static void Check(bool success,string message){if(!success)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}

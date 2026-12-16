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
  using(var friendlyDoc=JsonDocument.Parse(json.Replace("Cratebase-Windows-"+build+".zip","CrateBase.v0.3.0.zip")))
  {
   var friendly=GitHubUpdates.Parse(friendlyDoc.RootElement)!;Check(!friendly.BuildKnown&&friendly.Tag=="v0.3.0","Version-named release ZIPs are recognized without inventing their internal build timestamp");
   var friendlyPackage=await updater.DownloadAsync(friendly,Path.Combine(directory,"friendly-download"),null,default);
   Check(GitHubUpdates.ReadBuild(Path.Combine(friendlyPackage,"payload","desktop"))==build,"Version-named ZIP still verifies its digest and matching internal build metadata");
  }
  using(var mislabeled=JsonDocument.Parse(json.Replace("Cratebase-Windows-"+build+".zip","CrateBase.v9.9.9.zip")))Check(GitHubUpdates.Parse(mislabeled.RootElement)==null,"Version-named ZIP must match its release tag");
  await Refuses(()=>updater.DownloadAsync(found! with{Sha256=new string('0',64)},Path.Combine(directory,"bad-hash"),null,default),"Corrupted update bytes are refused before extraction");
  using var noReleaseClient=new HttpClient(new Handler(_=>new(HttpStatusCode.NotFound)));Check(await new GitHubUpdates(noReleaseClient).CheckAsync(default)==null,"Repository without a published release is handled normally");
  using var limited=new HttpClient(new Handler(_=>new(HttpStatusCode.Forbidden)));await Refuses(async()=>{await new GitHubUpdates(limited).CheckAsync(default);},"GitHub rate limits are reported without offering a package");
  using var missingDigest=JsonDocument.Parse(json.Replace("sha256:"+digest,""));await Refuses(()=>Task.FromResult(GitHubUpdates.Parse(missingDigest.RootElement)),"Missing digest cannot authorize an update");
  using var wrongHost=JsonDocument.Parse(json.Replace("https://github.com/","https://example.com/"));await Refuses(()=>Task.FromResult(GitHubUpdates.Parse(wrongHost.RootElement)),"Asset links outside the configured repository are refused");
  using var draft=JsonDocument.Parse(json.Replace("\"draft\":false","\"draft\":true"));Check(GitHubUpdates.Parse(draft.RootElement)==null,"Draft releases are never offered");
  var malicious=Path.Combine(directory,"traversal.zip");using(var archive=ZipFile.Open(malicious,ZipArchiveMode.Create)){using var writer=new StreamWriter(archive.CreateEntry("../outside.txt").Open());writer.Write("unsafe");}
  await Refuses(()=>Task.FromResult(GitHubUpdates.Extract(malicious,Path.Combine(directory,"traversal"),build)),"Archive traversal cannot write outside staging");Check(!File.Exists(Path.Combine(directory,"outside.txt")),"Traversal leaves the external target untouched");
  await Refuses(()=>Task.FromResult(GitHubUpdates.Extract(zip,Path.Combine(directory,"mismatch"),"20261216-190000")),"Package version must match the release asset build");
  var sha=new string('a',40);var node=System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();node["prerelease"]=true;node["tag_name"]="main-"+sha;node["target_commitish"]=sha;
  node["assets"]![0]!["browser_download_url"]="https://github.com/DevBaka/CrateBase/releases/download/main-"+sha+"/Cratebase-Windows-"+build+".zip";
  var mainJson=node.ToJsonString();var metadataCalls=0;
  using var mainClient=new HttpClient(new Handler(request=>{metadataCalls++;return new(HttpStatusCode.OK){Content=new StringContent(request.RequestUri!.AbsolutePath.EndsWith("/commits/main")?JsonSerializer.Serialize(new{sha,commit=new{message="New main work"}}):mainJson)};}));
  var mainUpdater=new GitHubUpdates(mainClient);var main=await mainUpdater.CheckMainAsync(new string('b',40),default);
  Check(main is {Current:false,Package:{Channel:"main"}}&&main.Package.Commit==sha,"Main detects the exact branch commit and offers its prerelease package");
  metadataCalls=0;Check(await mainUpdater.CheckMainAsync(sha,default) is {Current:true,Package:not null}&&metadataCalls==2,"Matching installed SHA remains current and retains its exact verified package for an explicit repair download");
  using var pendingClient=new HttpClient(new Handler(request=>request.RequestUri!.AbsolutePath.EndsWith("/commits/main")?new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{sha,commit=new{message="Building"}}))}:new(HttpStatusCode.NotFound)));
  Check(await new GitHubUpdates(pendingClient).CheckMainAsync(null,default) is {Current:false,Package:null},"Unbuilt main commits are detected without offering an old or unrelated package");
  foreach(var state in new[]{"in_progress","completed"})
  {
   using var buildClient=new HttpClient(new Handler(request=>request.RequestUri!.AbsolutePath.EndsWith("/commits/main")?new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{sha,commit=new{message="Building"}}))}:request.RequestUri.AbsolutePath.Contains("/actions/workflows/")?new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{workflow_runs=new[]{new{head_sha=sha,status=state,conclusion=state=="completed"?"failure":null,html_url="https://github.com/DevBaka/CrateBase/actions/runs/123"}}}))}:new(HttpStatusCode.NotFound)));
   var building=await new GitHubUpdates(buildClient).CheckMainAsync(null,default);
   Check(building.Package==null&&building.Waiting==(state=="in_progress")&&building.BuildUrl?.EndsWith("/123")==true&&GitHubUpdates.Describe(building).Contains(state=="in_progress"?"gerade":"nicht erfolgreich"),"Main reports actual "+state+" build status and exposes its validated run link");
  }
  using(var doc=JsonDocument.Parse(mainJson)){Check(GitHubUpdates.Parse(doc.RootElement)==null,"Stable channel excludes automated main prereleases");}
  node["target_commitish"]=new string('b',40);using(var doc=JsonDocument.Parse(node.ToJsonString()))await Refuses(()=>Task.FromResult(GitHubUpdates.Parse(doc.RootElement,sha)),"Main release must target the exact current commit");
  await Refuses(()=>Task.FromResult(GitHubUpdates.Extract(zip,Path.Combine(directory,"no-commit"),build,expectedCommit:sha)),"A main download without its expected embedded commit is rejected");
  var mainZip=Path.Combine(directory,"main.zip");using(var archive=ZipFile.Open(mainZip,ZipArchiveMode.Create)){
   void Add(string name,string content){using var writer=new StreamWriter(archive.CreateEntry(name).Open());writer.Write(content);}
   Add("installer.bat","fixture");Add("scripts/install-cratebase.ps1","fixture");Add("payload/manifest.json",JsonSerializer.Serialize(new{build}));Add("payload/desktop/cratebase-build.json",JsonSerializer.Serialize(new{build,commit=sha,dirty=false}));
  }
  var mainPackage=GitHubUpdates.Extract(mainZip,Path.Combine(directory,"main-flat"),build,expectedCommit:sha);
  Check(GitHubUpdates.ReadCommit(Path.Combine(mainPackage,"payload","desktop"))==sha,"Flat installer ZIP retains the verified main commit");
 }
 private static async Task Refuses(Func<Task> action,string message){try{await action();}catch(IOException){Check(true,message);return;}throw new Exception(message);}
 private static void Check(bool success,string message){if(!success)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}

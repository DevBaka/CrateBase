using Cratebase.Analysis;
internal static class VisualizerAnalysisChecks {
 public static async Task RunAsync(){
  var a=Cratebase.Server.CollabTrack.From(new(){Id=1,Title="Outgoing",DurationMs=100000});var b=Cratebase.Server.CollabTrack.From(new(){Id=2,Title="Incoming",DurationMs=120000});var ea=new Cratebase.Server.CollabRoomEntry(Guid.NewGuid(),1,"Test","Outgoing");var eb=new Cratebase.Server.CollabRoomEntry(Guid.NewGuid(),2,"Test","Incoming");
  var mix=new Cratebase.Server.RoomMixInfo("private-mix",2,new(40000,50000,70000,5000),1.02,"genre","private analysis",1);
  var room=new Cratebase.Server.CollabRoomState(1,[ea,eb],0,true,49999,DateTime.UtcNow,"Test",a,Mix:mix);
  var before=Cratebase.Server.LibraryServer.SelectRoomVisual(room);var after=Cratebase.Server.LibraryServer.SelectRoomVisual(room with{PositionMs=50000});var handoff=Cratebase.Server.LibraryServer.SelectRoomVisual(room with{Track=b,Index=1,Mix=null,PositionMs=35600});
  if(before.Title!="Outgoing"||after.Title!="Incoming"||Math.Abs(after.PositionMs-15200)>1||after.Identity!=handoff.Identity)throw new Exception("Public title/wave identity or incoming tempo clock changes at the wrong point");
  Console.WriteLine("PASS: Public title and waveform switch exactly at bass trade, use the incoming source clock and keep identity at the later handoff");
  using var analyzer=new PcmVisualAnalyzer();
  for(var chunk=0;chunk<100;chunk++){var bytes=new byte[512*8];for(var i=0;i<512;i++){var value=(float)(.4*Math.Sin(2*Math.PI*100*(chunk*512+i)/44100));BitConverter.TryWriteBytes(bytes.AsSpan(i*8,4),value);BitConverter.TryWriteBytes(bytes.AsSpan(i*8+4,4),value);}analyzer.Offer(bytes,(chunk+1)*512d/44100*1000);await Task.Delay(2);}
  analyzer.Dispose();await analyzer.Completion.WaitAsync(TimeSpan.FromSeconds(5));var frame=analyzer.Read(100*512d/44100*1000);
  if(frame.Spectrum.Length!=48||frame.Bass<=frame.High||frame.Level<.2||frame.Spectrum.Any(v=>!double.IsFinite(v)||v<0||v>1))throw new Exception("PCM frequency analysis failed");
  if(analyzer.Read(100000).Level!=0)throw new Exception("Stale audio features were retained");
  Console.WriteLine("PASS: Small PCM reads combine into bounded spectral analysis; bass is detected, features remain finite and stale frames expire");
 }
}

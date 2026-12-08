using System.Diagnostics;
using System.Runtime.InteropServices;
using Cratebase.Analysis;
using Cratebase.Core.Models;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using NAudio.Wasapi.CoreAudioApi;
using NAudio.Wasapi.CoreAudioApi.Interfaces;
namespace Cratebase.Audio;
/// <summary>Read-only Windows process loopback: never opens a microphone or a device-wide capture.</summary>
public sealed class ProcessAudioVisuals {
 public static ProcessAudioVisuals Shared {get;}=new();
 private readonly object gate=new();private Task? capture;private readonly Stopwatch clock=Stopwatch.StartNew();private long requested;private long retryAfter;private PcmVisualAnalyzer? analyzer;
 public string? Error {get;private set;}
 public bool IsCapturing {get;private set;}public long CapturedFrames {get;private set;}public double Peak {get;private set;}
 public AudioVisualFrame Read(){lock(gate){requested=Environment.TickCount64;if((capture==null||capture.IsCompleted)&&Environment.TickCount64>=retryAfter){Error=null;capture=Task.Run(Run);}return analyzer?.Read(clock.Elapsed.TotalMilliseconds)??AudioVisualFrame.Silent;}}
 private void Run(){
  if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,20348)){Error="Prozess-Audioanalyse benötigt Windows 11 beziehungsweise Build 20348 oder neuer.";retryAfter=Environment.TickCount64+30000;return;}
  var com=CoInitializeEx(IntPtr.Zero,0);
  var parameters=Marshal.AllocCoTaskMem(12);var variant=Marshal.AllocCoTaskMem(24);AudioClient? client=null;
  using var meter=new PcmVisualAnalyzer();analyzer=meter;
  try{
   Marshal.Copy(new byte[24],0,variant,24);Marshal.WriteInt32(parameters,0,1);Marshal.WriteInt32(parameters,4,Environment.ProcessId);Marshal.WriteInt32(parameters,8,0);
   Marshal.WriteInt16(variant,0,65);Marshal.WriteInt32(variant,8,12);Marshal.WriteIntPtr(variant,16,parameters);
   var completion=new Completion();Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync("VAD\\Process_Loopback",typeof(IAudioClient).GUID,variant,completion,out var operation));
   var raw=completion.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();GC.KeepAlive(operation);client=new AudioClient(raw);
   client.Initialize(AudioClientShareMode.Shared,AudioClientStreamFlags.Loopback|AudioClientStreamFlags.EventCallback,(long)1000000,0,WaveFormat.CreateIeeeFloatWaveFormat(44100,2),Guid.Empty);
   using var ready=new AutoResetEvent(false);client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());var input=client.AudioCaptureClient;client.Start();IsCapturing=true;
   while(Environment.TickCount64-Interlocked.Read(ref requested)<15000){
    ready.WaitOne(100);while(input.GetNextPacketSize()>0){var ptr=input.GetBuffer(out var frames,out var flags);try{CapturedFrames+=frames;var bytes=new byte[frames*8];if((flags&AudioClientBufferFlags.Silent)==0)Marshal.Copy(ptr,bytes,0,bytes.Length);for(var i=0;i<bytes.Length;i+=4)Peak=Math.Max(Peak,Math.Abs(BitConverter.ToSingle(bytes,i)));for(var at=0;at<bytes.Length;at+=16384)meter.Offer(bytes.AsSpan(at,Math.Min(16384,bytes.Length-at)),clock.Elapsed.TotalMilliseconds);}finally{input.ReleaseBuffer(frames);}}
   }
  }catch(Exception ex){Error="Prozess-Audioanalyse nicht verfügbar: "+ex.Message;retryAfter=Environment.TickCount64+15000;}
  finally{IsCapturing=false;try{client?.Stop();}catch{}client?.Dispose();Marshal.FreeCoTaskMem(variant);Marshal.FreeCoTaskMem(parameters);if(com>=0)CoUninitialize();if(ReferenceEquals(analyzer,meter))analyzer=null;}
 }
 [DllImport("ole32.dll")]private static extern int CoInitializeEx(IntPtr reserved,uint mode);
 [DllImport("ole32.dll")]private static extern void CoUninitialize();
 [DllImport("Mmdevapi.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
 private static extern int ActivateAudioInterfaceAsync(string deviceInterfacePath,[MarshalAs(UnmanagedType.LPStruct)]Guid riid,IntPtr activationParams,IActivateAudioInterfaceCompletionHandler completionHandler,out IActivateAudioInterfaceAsyncOperation operation);
 [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
 private sealed class Completion:IActivateAudioInterfaceCompletionHandler,IAgileMarker {
  public TaskCompletionSource<IAudioClient> Ready {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
  public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation){try{operation.GetActivateResult(out var hr,out var result);Marshal.ThrowExceptionForHR(hr);Ready.TrySetResult((IAudioClient)result);}catch(Exception ex){Ready.TrySetException(ex);}}
 }
 [ComImport,Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]private interface IAgileMarker {}
}

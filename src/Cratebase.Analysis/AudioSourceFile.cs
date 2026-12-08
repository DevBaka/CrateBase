namespace Cratebase.Analysis;
/// <summary>Cheap eligibility check; existence alone admits empty placeholder files.</summary>
public static class AudioSourceFile {
 public static bool HasData(string path){try{var file=new FileInfo(path);return file.Exists&&file.Length>0;}catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}}
}
public sealed class AudioDecodeException(string path,string detail):IOException($"Audiodatei nicht lesbar: {path} · {detail}") { public string SourcePath {get;}=path; }

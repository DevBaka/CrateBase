using Cratebase.Core.Models;
namespace Cratebase.Server;
internal static class CollectionFileLayout
{
    public static string Extension(string file,string fallback)
    {
        Span<byte> header=stackalloc byte[16];using var input=File.OpenRead(file);var n=input.Read(header);header=header[..n];
        if(header.StartsWith("fLaC"u8))return ".flac";
        if(header.StartsWith("RIFF"u8)&&n>=12&&header[8..12].SequenceEqual("WAVE"u8))return ".wav";
        if(header.StartsWith("FORM"u8)&&n>=12&&(header[8..12].SequenceEqual("AIFF"u8)||header[8..12].SequenceEqual("AIFC"u8)))return ".aiff";
        if(n>=8&&header[4..8].SequenceEqual("ftyp"u8))return ".m4a";
        if(header.StartsWith("OggS"u8))return fallback.Trim('.').Equals("opus",StringComparison.OrdinalIgnoreCase)?".opus":".ogg";
        if(header.StartsWith("ID3"u8)||n>=2&&header[0]==255&&(header[1]&224)==224&&(header[1]&6)!=0)return ".mp3";
        return "."+fallback.Trim('.').ToLowerInvariant();
    }
    public static string Relative(string root,Track track,string extension,int collision=1)
    {
        static string Part(string? text,string fallback,int length){var value=Collaboration.SafeName(string.IsNullOrWhiteSpace(text)?fallback:text);return value[..Math.Min(value.Length,length)];}
        var genre=Part((track.SubGenre??track.GenreRaw)?.Split(';',StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(),"Unsortiert",35);
        var artist=Part(track.Artist,"Unbekannter Artist",45);var title=Part(track.Title,"Ohne Titel",100);
        var suffix=collision>1?$" ({collision})":"";var budget=Math.Max(30,Math.Min(120,235-Path.GetFullPath(root).Length-genre.Length-artist.Length-extension.Length-suffix.Length-3));
        var name=Part(artist+" - "+title,"Ohne Titel",budget)+suffix+extension;
        return Path.Combine(genre,artist,name).Replace('\\','/');
    }
}

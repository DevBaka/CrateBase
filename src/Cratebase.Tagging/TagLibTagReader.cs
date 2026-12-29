using System.Linq;
using System.Globalization;
using Cratebase.Core.Abstractions;

namespace Cratebase.Tagging;

/// <summary>
/// Liest Tags/Technikdaten via TagLib-Sharp. Fängt bewusst jede Exception ab und gibt
/// stattdessen null zurück – bei ~100k Dateien sind ein paar kaputte/exotische Files
/// normal, und die dürfen einen Bibliotheks-Scan nicht abbrechen (s. ITagReader.Read).
/// </summary>
public sealed class TagLibTagReader : ITagReader
{
    private static readonly string[] SupportedExtensions = [".mp3", ".flac", ".wav", ".aiff", ".aif", ".m4a", ".ogg", ".opus"];

    public bool CanRead(string filePath) =>
        SupportedExtensions.Contains(Path.GetExtension(filePath), StringComparer.OrdinalIgnoreCase);

    public TrackTags? Read(string filePath)
    {
        try
        {
            using var file = TagLib.File.Create(filePath);
            var tag = file.Tag;
            var properties = file.Properties;

            return new TrackTags(
                DurationMs: (int)properties.Duration.TotalMilliseconds,
                BitrateKbps: properties.AudioBitrate > 0 ? properties.AudioBitrate : null,
                SampleRateHz: properties.AudioSampleRate > 0 ? properties.AudioSampleRate : null,
                Channels: properties.AudioChannels > 0 ? properties.AudioChannels : null,
                Title: NullIfBlank(tag.Title),
                Artist: NullIfBlank(tag.FirstPerformer ?? tag.FirstAlbumArtist),
                Album: NullIfBlank(tag.Album),
                AlbumArtist: NullIfBlank(tag.FirstAlbumArtist),
                TrackNumber: tag.Track > 0 ? (int)tag.Track : null,
                Year: tag.Year > 0 ? (int)tag.Year : null,
                GenreRaw: NullIfBlank(tag.FirstGenre),
                Comment: NullIfBlank(tag.Comment),
                Bpm: ReadBpm(file),
                MusicalKey: NullIfBlank(tag.InitialKey));
        }
        catch (Exception)
        {
            // Absichtlich breit gefangen: TagLib-Sharp wirft für viele "kaputte" Dateien
            // unterschiedlichste Exception-Typen (CorruptFileException, IO, unsupported
            // format, ...). Der Scanner behandelt einen null-Rückgabewert als "Tags nicht
            // lesbar" und legt den Track trotzdem mit Datei-Basisdaten an.
            return null;
        }
    }

    private static double? ReadBpm(TagLib.File file)
    {
        // TagLib's integer convenience property can interpret 124.00 as 12400
        // under German number formatting. Read the original text as a decimal.
        string? text=null;
        if(file.GetTag(TagLib.TagTypes.Id3v2,false) is TagLib.Id3v2.Tag id3)
            text=TagLib.Id3v2.TextInformationFrame.Get(id3,"TBPM",false)?.Text?.FirstOrDefault();
        if(string.IsNullOrWhiteSpace(text)&&file.GetTag(TagLib.TagTypes.Xiph,false) is TagLib.Ogg.XiphComment xiph)
            text=xiph.GetField("BPM").FirstOrDefault();
        if(!string.IsNullOrWhiteSpace(text)&&double.TryParse(text.Trim().Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out var bpm)&&double.IsFinite(bpm)&&bpm is >0 and <=1000)return bpm;
        var whole=file.Tag.BeatsPerMinute;return whole is >0 and <=1000?whole:null;
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

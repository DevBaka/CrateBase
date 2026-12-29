"""Deterministic catalog boundaries without network access or audio downloads."""
import importlib.util
import pathlib
import unittest

path = pathlib.Path(__file__).resolve().parents[1] / "src/Cratebase.Analysis/Scripts/music_discovery.py"
spec = importlib.util.spec_from_file_location("music_discovery", path)
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


def song(vid="abcdefghijk", **overrides):
    result = dict(videoId=vid, title="Fixture", artists=[dict(name="Artist")],
                  album=dict(id="album", name="Album"), duration_seconds=180,
                  videoType="MUSIC_VIDEO_TYPE_ATV")
    result.update(overrides)
    return result


class Catalog:
    def __init__(self, rows):
        self.rows = rows

    def search(self, query, filter, limit):
        return self.rows

    def get_playlist(self, query, limit):
        return dict(title="Seeds", tracks=[song()])

    def get_watch_playlist(self, **kwargs):
        return dict(tracks=self.rows)

    def get_album(self, key):
        return dict(year="2026" if key == "new" else "2020", title="Album", tracks=[song()])


class DiscoveryChecks(unittest.TestCase):
    def test_video_boundaries(self):
        rows = [song(), song("lmnopqrstuv", videoType="MUSIC_VIDEO_TYPE_UGC"),
                song("0123456789A", videoType="MUSIC_VIDEO_TYPE_OMV"),
                song("0123456789B", title="Song reaction"),
                song("0123456789C", duration_seconds=8000),
                song("0123456789D", isAvailable=False)]
        self.assertEqual(["abcdefghijk"], [r["videoId"] for r in module.collect(dict(query="Techno"), Catalog(rows))["tracks"]])
        allowed = module.collect(dict(query="Techno", includeMusicVideos=True), Catalog(rows))["tracks"]
        self.assertEqual({"abcdefghijk", "0123456789A"}, {r["videoId"] for r in allowed})

    def test_seed_and_repeat_exclusion(self):
        rows = [song(), song("lmnopqrstuv"), song("0123456789A")]
        result = module.collect(dict(mode="recommendations", query="playlist", exclude=["0123456789A"]), Catalog(rows))
        self.assertEqual(["lmnopqrstuv"], [r["videoId"] for r in result["tracks"]])
        self.assertIsNone(result["tracks"][0]["releaseYear"])

    def test_release_year_is_metadata(self):
        result = module.collect(dict(mode="releases", query="Techno", year=2026), Catalog([dict(browseId="old"), dict(browseId="new")]))
        self.assertEqual(1, len(result["tracks"]))
        self.assertEqual(2026, result["tracks"][0]["releaseYear"])
        self.assertIn("Metadaten", result["note"])


if __name__ == "__main__":
    unittest.main()

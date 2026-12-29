"""Public music metadata only. No account, cookies, audio or media access here."""
import json
import re
import sys
import functools
import requests
from ytmusicapi import YTMusic


def collect(request, yt):
    mode = request.get("mode", "genre")
    query = request.get("query", "").strip()
    allow_videos = request.get("includeMusicVideos", False)
    excluded = set(request.get("exclude", []))
    year = request.get("year")
    rows = []
    notes = []
    seen = set(excluded)

    def add(track, reason, release_year=None, song_search=False):
        vid = track.get("videoId", "")
        kind = track.get("videoType")
        album = track.get("album") or {}
        artists = [a.get("name", "") for a in track.get("artists", []) if a.get("name")]
        # Song search sometimes omits videoType; album + artist identify catalog songs.
        catalog = kind == "MUSIC_VIDEO_TYPE_ATV" or (not kind and song_search and bool(album.get("id")))
        official_video = allow_videos and kind == "MUSIC_VIDEO_TYPE_OMV"
        if not (catalog or official_video) or not artists or track.get("isAvailable") is False:
            return
        if not re.fullmatch(r"[A-Za-z0-9_-]{11}", vid) or vid in seen:
            return
        title = track.get("title", "").strip()
        # Conservative safeguards, including catalog entries such as reaction podcasts.
        if not title or re.search(r"\b(reaction|reacts|tutorial|interview|podcast|full set|dj set|acapella|a cappella|instrumental only)\b", title, re.I):
            return
        seconds = track.get("duration_seconds")
        if not seconds:
            try:
                seconds = 0
                for part in (track.get("duration") or track.get("length") or "").split(":"):
                    seconds = seconds * 60 + int(part)
            except ValueError:
                seconds = 0
        if not isinstance(seconds, (int, float)) or not 45 <= seconds <= 1800:
            return
        seen.add(vid)
        raw_year = str(release_year or track.get("year") or "")
        rows.append(dict(videoId=vid, title=title[:250], artist=", ".join(artists)[:250],
                         album=str(album.get("name", ""))[:250], durationSeconds=int(seconds),
                         releaseYear=int(raw_year) if re.fullmatch(r"\d{4}", raw_year) else None,
                         musicVideo=official_video, reason=reason))

    if mode == "releases":
        # A year is an album metadata value, never inferred from an upload date/query.
        albums = yt.search(f"{query} {year}", filter="albums", limit=10)
        for album in albums[:8]:
            try:
                detail = yt.get_album(album["browseId"])
                if str(detail.get("year")) != str(year):
                    continue
                for track in detail.get("tracks", []):
                    track = dict(track, album={"id": album["browseId"], "name": detail.get("title", album.get("title", ""))})
                    if not track.get("artists"):
                        track["artists"] = detail.get("artists", [])
                    add(track, "Album-Suche · " + query, year, song_search=True)
            except Exception:
                notes.append("Ein Album war nicht abrufbar.")
            if len(rows) >= 30:
                break
        notes.append("Jahr laut Album-Metadaten; Genre ist ein Suchbegriff, keine verifizierte Genrezuordnung. Wiederveröffentlichungen sind möglich.")
    elif mode in ("playlist", "recommendations", "radio"):
        if mode == "radio":
            seeds = [{"videoId": query}]
            title = "YouTube-Music-Radio"
        else:
            playlist = yt.get_playlist(query, limit=50)
            seeds = playlist.get("tracks", [])[:50]
            title = playlist.get("title", "Playlist")
        if mode == "playlist":
            for track in seeds:
                add(track, "Aus Playlist · " + title)
        else:
            # Never present existing playlist members as fresh recommendations.
            seen.update(t.get("videoId") for t in seeds)
            for seed in seeds[:3]:
                if not seed.get("videoId"):
                    continue
                try:
                    radio = yt.get_watch_playlist(videoId=seed["videoId"], radio=True, limit=25)
                    for track in radio.get("tracks", []):
                        add(track, "Radio-Vorschlag zu · " + title)
                except Exception:
                    notes.append("Ein Radio-Vorschlag war nicht abrufbar.")
                if len(rows) >= 30:
                    break
        notes.append("Nur öffentliche Playlisten. Empfehlungen stammen von YouTube Music und sind nicht kontopersonalisiert.")
    else:
        for track in yt.search(query, filter="songs", limit=40):
            add(track, "Song-Suche · " + query, song_search=True)
        if allow_videos:
            for track in yt.search(query, filter="videos", limit=10):
                add(track, "Offizielles Musikvideo · " + query)
    return dict(tracks=rows[:40], note=" ".join(dict.fromkeys(notes)))


if __name__ == "__main__":
    try:
        request = json.loads(sys.stdin.read(100_000))
        session = requests.Session()
        session.request = functools.partial(session.request, timeout=12)
        yt = YTMusic(language="en", location="DE", requests_session=session)
        print(json.dumps(collect(request, yt), ensure_ascii=False))
    except Exception as error:
        # No raw response bodies, credentials or profile paths in UI errors.
        print(json.dumps({"error": "YouTube Music ist gerade nicht erreichbar oder die öffentliche Quelle fehlt (" + type(error).__name__ + ")."}))
        sys.exit(1)

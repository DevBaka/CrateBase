"""Cratebase media player and native HA music browser."""
from homeassistant.components.media_player import (
    MediaPlayerEntity, MediaPlayerEntityFeature, MediaPlayerState, BrowseMedia,
    MediaClass, MediaType,
)
from homeassistant.util import dt as dt_util
from .entity import CratebaseEntity
from .const import DOMAIN

async def async_setup_entry(hass, entry, async_add_entities):
    async_add_entities([CratebasePlayer(hass.data[DOMAIN][entry.entry_id])])

class CratebasePlayer(CratebaseEntity, MediaPlayerEntity):
    _attr_name = None
    _attr_icon = "mdi:disc-player"
    _attr_supported_features = (MediaPlayerEntityFeature.PLAY | MediaPlayerEntityFeature.PAUSE |
        MediaPlayerEntityFeature.NEXT_TRACK | MediaPlayerEntityFeature.PREVIOUS_TRACK |
        MediaPlayerEntityFeature.VOLUME_SET | MediaPlayerEntityFeature.VOLUME_STEP |
        MediaPlayerEntityFeature.SEEK | MediaPlayerEntityFeature.BROWSE_MEDIA | MediaPlayerEntityFeature.PLAY_MEDIA)
    @property
    def supported_features(self):
        features = self._attr_supported_features
        if self.coordinator.data.get("volumeAvailable") is False:
            features &= ~(MediaPlayerEntityFeature.VOLUME_SET | MediaPlayerEntityFeature.VOLUME_STEP)
        return features

    def __init__(self, coordinator):
        super().__init__(coordinator, "player")
        self._position_updated_at = dt_util.utcnow()

    def _handle_coordinator_update(self):
        self._position_updated_at = dt_util.utcnow()
        super()._handle_coordinator_update()

    @property
    def state(self):
        if not self.coordinator.data.get("trackId"):
            return MediaPlayerState.IDLE
        return MediaPlayerState.PLAYING if self.coordinator.data.get("playing") else MediaPlayerState.PAUSED
    @property
    def media_title(self):
        return self.coordinator.data.get("title")
    @property
    def media_artist(self):
        return self.coordinator.data.get("artist")
    @property
    def media_content_type(self):
        return MediaType.MUSIC
    @property
    def media_duration(self):
        return self.coordinator.data.get("durationMs", 0) / 1000
    @property
    def media_position(self):
        return self.coordinator.data.get("positionMs", 0) / 1000
    @property
    def media_position_updated_at(self):
        return self._position_updated_at
    @property
    def volume_level(self):
        return self.coordinator.data.get("volume", 0) / 100
    @property
    def extra_state_attributes(self):
        data = self.coordinator.data
        return {"cratebase_tags": data.get("tags", []), "cratebase_track_id": data.get("trackId"),
            "cratebase_volume_available": data.get("volumeAvailable", True), "cratebase_shared": data.get("shared", False), "cratebase_pending": data.get("pending", False)}

    async def async_media_play(self):
        await self.coordinator.action("play")
    async def async_media_pause(self):
        await self.coordinator.action("pause")
    async def async_media_next_track(self):
        await self.coordinator.action("next")
    async def async_media_previous_track(self):
        await self.coordinator.action("previous")
    async def async_set_volume_level(self, volume):
        await self.coordinator.action("volume_set", value=volume * 100)
    async def async_volume_up(self):
        await self.coordinator.action("volume", delta=5)
    async def async_volume_down(self):
        await self.coordinator.action("volume", delta=-5)
    async def async_media_seek(self, position):
        await self.coordinator.action("seek", position=position)
    async def async_play_media(self, media_type, media_id, **kwargs):
        if media_type != DOMAIN:
            from homeassistant.exceptions import HomeAssistantError
            raise HomeAssistantError("Choose a song in the Cratebase browser")
        await self.coordinator.play(media_id)
    async def async_browse_media(self, media_content_type=None, media_content_id=None):
        from .api import CratebaseError
        from homeassistant.components.media_player.errors import BrowseError
        try:
            page = await self.coordinator.client.browse(media_content_id)
        except CratebaseError as err:
            raise BrowseError(str(err)) from err
        children = [BrowseMedia(title=item["title"] + (" · " + item["subtitle"] if item.get("subtitle") else ""),
            media_class=MediaClass.DIRECTORY if item["folder"] else MediaClass.MUSIC,
            media_content_id=item["id"], media_content_type=DOMAIN,
            can_play=item["playable"], can_expand=item["folder"]) for item in page["items"]]
        if page.get("next"):
            children.append(BrowseMedia(title="Weitere Songs …", media_class=MediaClass.DIRECTORY,
                media_content_id=page["next"], media_content_type=DOMAIN, can_play=False, can_expand=True))
        return BrowseMedia(title=page["title"], media_class=MediaClass.DIRECTORY,
            media_content_id=media_content_id or "", media_content_type=DOMAIN,
            can_play=False, can_expand=True, children=children)

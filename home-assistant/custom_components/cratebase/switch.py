"""Individual tag switches for any standard Home Assistant dashboard."""
from homeassistant.components.switch import SwitchEntity
from .entity import CratebaseEntity
from .const import DOMAIN

async def async_setup_entry(hass, entry, async_add_entities):
    coord = hass.data[DOMAIN][entry.entry_id]
    async_add_entities([CratebaseTag(coord, tag) for tag in coord.catalog.get("tags", [])])

class CratebaseTag(CratebaseEntity, SwitchEntity):
    _attr_icon = "mdi:tag-outline"
    def __init__(self, coordinator, tag):
        self.key = tag["key"]
        super().__init__(coordinator, "tag_" + self.key)
        self._attr_name = "Tag · " + tag["label"]
    @property
    def available(self):
        return super().available and self.coordinator.data.get("trackId") is not None
    @property
    def is_on(self):
        return next((t.get("own", False) for t in self.coordinator.data.get("tags", []) if t["key"] == self.key), False)
    @property
    def extra_state_attributes(self):
        tag = next((t for t in self.coordinator.data.get("tags", []) if t["key"] == self.key), {})
        return {"set_by_others": tag.get("peer", False), "track_id": self.coordinator.data.get("trackId")}
    async def async_turn_on(self, **kwargs):
        if not self.is_on:
            await self.coordinator.action("tag", field=self.key, trackId=self.coordinator.data["trackId"])
    async def async_turn_off(self, **kwargs):
        if self.is_on:
            await self.coordinator.action("tag", field=self.key, trackId=self.coordinator.data["trackId"])

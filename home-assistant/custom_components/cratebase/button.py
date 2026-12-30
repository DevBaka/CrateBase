"""Transport buttons usable independently of the media-player card."""
from homeassistant.components.button import ButtonEntity
from .entity import CratebaseEntity
from .const import DOMAIN

async def async_setup_entry(hass, entry, async_add_entities):
    coord = hass.data[DOMAIN][entry.entry_id]
    async_add_entities([CratebaseButton(coord, action, name, icon) for action, name, icon in [
        ("previous", "Vorheriger Song", "mdi:skip-previous"),
        ("toggle", "Play / Pause", "mdi:play-pause"),
        ("next", "Nächster Song", "mdi:skip-next"),
    ]])

class CratebaseButton(CratebaseEntity, ButtonEntity):
    def __init__(self, coordinator, action, name, icon):
        super().__init__(coordinator, action)
        self.action = action
        self._attr_name = name
        self._attr_icon = icon
    async def async_press(self):
        await self.coordinator.action(self.action)

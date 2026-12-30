"""One shared polling loop per Cratebase PC/server."""
from datetime import timedelta
from homeassistant.helpers.update_coordinator import DataUpdateCoordinator, UpdateFailed
from homeassistant.exceptions import ConfigEntryAuthFailed, HomeAssistantError
from .api import CratebaseError, CratebaseAuthError
import logging

class CratebaseCoordinator(DataUpdateCoordinator):
    def __init__(self, hass, entry, client):
        super().__init__(hass, logging.getLogger(__name__), name=entry.title,
                         config_entry=entry, update_interval=timedelta(seconds=5))
        self.client = client
        self.entry = entry
        self.catalog = {}

    async def _async_update_data(self):
        try:
            return await self.client.state()
        except CratebaseAuthError as err:
            raise ConfigEntryAuthFailed(str(err)) from err
        except CratebaseError as err:
            raise UpdateFailed(str(err)) from err

    async def action(self, action, **values):
        try:
            data = await self.client.control(action, **values)
            self.async_set_updated_data(data)
            return data
        except CratebaseError as err:
            raise HomeAssistantError(str(err)) from err

    async def play(self, node):
        try:
            data = await self.client.play(node)
            self.async_set_updated_data(data)
            return data
        except CratebaseError as err:
            raise HomeAssistantError(str(err)) from err

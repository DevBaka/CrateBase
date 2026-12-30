"""Shared device identity."""
from homeassistant.helpers.update_coordinator import CoordinatorEntity
from homeassistant.helpers.device_registry import DeviceInfo
from .const import DOMAIN

class CratebaseEntity(CoordinatorEntity):
    _attr_has_entity_name = True
    def __init__(self, coordinator, suffix):
        super().__init__(coordinator)
        self._attr_unique_id = coordinator.entry.entry_id + "_" + suffix
        self._attr_device_info = DeviceInfo(identifiers={(DOMAIN, coordinator.entry.entry_id)},
            name=coordinator.entry.title, manufacturer="Cratebase", model="DJ Library Workspace")

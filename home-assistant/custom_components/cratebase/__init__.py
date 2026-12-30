"""Cratebase local dashboard integration."""
from .validation import vol, Schema
from homeassistant.core import HomeAssistant, ServiceCall
from homeassistant.helpers.aiohttp_client import async_get_clientsession
from homeassistant.helpers import entity_registry as er
from homeassistant.exceptions import HomeAssistantError
from homeassistant.components import websocket_api
from homeassistant.auth.permissions.const import POLICY_CONTROL, POLICY_READ
from .api import CratebaseClient, CratebaseError
from .coordinator import CratebaseCoordinator
from .const import DOMAIN, CONF_URL, CONF_KEY, PLATFORMS

async def async_setup(hass, config):
    hass.data.setdefault(DOMAIN, {})
    for handler in (ws_library, ws_play, ws_control, ws_catalog, ws_invitation):
        websocket_api.async_register_command(hass, handler)

    async def service_coordinator(call):
        entity_id = call.data["entity_id"]
        if call.context.user_id:
            user = await hass.auth.async_get_user(call.context.user_id)
            if user is None or not user.permissions.check_entity(entity_id, POLICY_CONTROL):
                raise HomeAssistantError("Cratebase entity access denied")
        return resolve(hass, entity_id)

    async def tag(call: ServiceCall):
        coordinator = await service_coordinator(call)
        track = coordinator.data.get("trackId")
        if track is None:
            raise HomeAssistantError("No song is loaded")
        await coordinator.action("tag", field=call.data["tag"], trackId=track)

    async def playlist(call: ServiceCall):
        coord = await service_coordinator(call)
        await coord.action("playlist", trackId=coord.data.get("trackId"), playlistId=call.data["playlist_id"])

    async def volume(call: ServiceCall):
        coord = await service_coordinator(call)
        await coord.action("volume", delta=call.data["step"])

    hass.services.async_register(DOMAIN, "tag", tag, schema=Schema({vol.Required("entity_id"): str, vol.Required("tag"): str}))
    hass.services.async_register(DOMAIN, "add_to_playlist", playlist, schema=Schema({vol.Required("entity_id"): str, vol.Required("playlist_id"): vol.Coerce(int)}))
    hass.services.async_register(DOMAIN, "volume_step", volume, schema=Schema({vol.Required("entity_id"): str, vol.Required("step", default=5): vol.All(vol.Coerce(float), vol.Range(min=-100, max=100))}))
    return True

async def async_setup_entry(hass, entry):
    client = CratebaseClient(async_get_clientsession(hass), entry.data[CONF_URL], entry.data[CONF_KEY])
    coordinator = CratebaseCoordinator(hass, entry, client)
    await coordinator.async_config_entry_first_refresh()
    try:
        coordinator.catalog = await client.catalog()
    except CratebaseError as err:
        from homeassistant.exceptions import ConfigEntryNotReady
        raise ConfigEntryNotReady(str(err)) from err
    hass.data[DOMAIN][entry.entry_id] = coordinator
    await hass.config_entries.async_forward_entry_setups(entry, PLATFORMS)
    return True

async def async_unload_entry(hass, entry):
    if await hass.config_entries.async_unload_platforms(entry, PLATFORMS):
        hass.data[DOMAIN].pop(entry.entry_id, None)
        return True
    return False

def resolve(hass, entity_id):
    entity = er.async_get(hass).async_get(entity_id)
    if entity is None or entity.platform != DOMAIN or entity.config_entry_id not in hass.data.get(DOMAIN, {}):
        raise HomeAssistantError("Select a configured Cratebase player")
    return hass.data[DOMAIN][entity.config_entry_id]

async def execute(hass, connection, message, operation, *, control=False):
    try:
        entity_id = message["entity_id"]
        if not connection.user.permissions.check_entity(entity_id, POLICY_CONTROL if control else POLICY_READ):
            connection.send_error(message["id"], "unauthorized", "Cratebase entity access denied")
            return
        result = await operation(resolve(hass, entity_id))
        connection.send_result(message["id"], result)
    except (CratebaseError, HomeAssistantError, ValueError, KeyError) as err:
        connection.send_error(message["id"], "cratebase_error", str(err))

@websocket_api.websocket_command({vol.Required("type"): "cratebase/library", vol.Required("entity_id"): str, vol.Optional("node"): str, vol.Optional("search"): str})
@websocket_api.async_response
async def ws_library(hass, connection, msg):
    await execute(hass, connection, msg, lambda c: c.client.browse(msg.get("node"), msg.get("search")))

@websocket_api.websocket_command({vol.Required("type"): "cratebase/play", vol.Required("entity_id"): str, vol.Required("node"): str})
@websocket_api.async_response
async def ws_play(hass, connection, msg):
    await execute(hass, connection, msg, lambda c: c.play(msg["node"]), control=True)

@websocket_api.websocket_command({vol.Required("type"): "cratebase/control", vol.Required("entity_id"): str, vol.Required("action"): vol.In(["tag", "playlist", "volume", "next", "previous", "toggle"]), vol.Optional("field"): str, vol.Optional("trackId"): vol.Coerce(int), vol.Optional("playlistId"): vol.Coerce(int), vol.Optional("delta"): vol.All(vol.Coerce(float), vol.Range(min=-100, max=100))})
@websocket_api.async_response
async def ws_control(hass, connection, msg):
    values = {k: msg[k] for k in ("field", "trackId", "playlistId", "delta") if k in msg}
    await execute(hass, connection, msg, lambda c: c.action(msg["action"], **values), control=True)

@websocket_api.websocket_command({vol.Required("type"): "cratebase/catalog", vol.Required("entity_id"): str})
@websocket_api.async_response
async def ws_catalog(hass, connection, msg):
    await execute(hass, connection, msg, lambda c: c.client.catalog())

@websocket_api.websocket_command({vol.Required("type"): "cratebase/invitation", vol.Required("entity_id"): str})
@websocket_api.require_admin
@websocket_api.async_response
async def ws_invitation(hass, connection, msg):
    await execute(hass, connection, msg, lambda c: c.client.invitation(), control=True)

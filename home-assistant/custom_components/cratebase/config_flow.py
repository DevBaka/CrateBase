"""Configure a local Cratebase instance without YAML."""
from .validation import vol, Schema
from homeassistant import config_entries
from homeassistant.helpers import selector
from homeassistant.helpers.aiohttp_client import async_get_clientsession
from .api import CratebaseClient, CratebaseAuthError, CratebaseError, normalize_url
from .const import DOMAIN, CONF_URL, CONF_KEY

class CratebaseConfigFlow(config_entries.ConfigFlow, domain=DOMAIN):
    VERSION = 1
    async def async_step_user(self, user_input=None):
        errors = {}
        if user_input is not None:
            try:
                url = normalize_url(user_input[CONF_URL])
                await CratebaseClient(async_get_clientsession(self.hass), url, user_input[CONF_KEY]).state()
                await self.async_set_unique_id(url.lower())
                self._abort_if_unique_id_configured()
                return self.async_create_entry(title=user_input.get("name") or "Cratebase", data={**user_input, CONF_URL: url})
            except CratebaseAuthError:
                errors["base"] = "invalid_auth"
            except CratebaseError:
                errors["base"] = "cannot_connect"
            except ValueError:
                errors["base"] = "invalid_url"
        return self.async_show_form(step_id="user", data_schema=Schema({
            vol.Required(CONF_URL, default=(user_input or {}).get(CONF_URL, "http://192.168.1.10:5874")): str,
            vol.Required(CONF_KEY): selector.TextSelector(selector.TextSelectorConfig(type=selector.TextSelectorType.PASSWORD)),
            vol.Optional("name", default=(user_input or {}).get("name", "Cratebase")): str,
        }), errors=errors)

    async def async_step_reauth(self, entry_data):
        self._reauth_entry = self._get_reauth_entry()
        return await self.async_step_reauth_confirm()

    async def async_step_reauth_confirm(self, user_input=None):
        errors = {}
        if user_input is not None:
            try:
                await CratebaseClient(async_get_clientsession(self.hass), self._reauth_entry.data[CONF_URL], user_input[CONF_KEY]).state()
                return self.async_update_reload_and_abort(self._reauth_entry, data_updates={CONF_KEY: user_input[CONF_KEY]})
            except CratebaseAuthError:
                errors["base"] = "invalid_auth"
            except CratebaseError:
                errors["base"] = "cannot_connect"
        return self.async_show_form(step_id="reauth_confirm", data_schema=Schema({vol.Required(CONF_KEY): selector.TextSelector(selector.TextSelectorConfig(type=selector.TextSelectorType.PASSWORD))}), errors=errors)

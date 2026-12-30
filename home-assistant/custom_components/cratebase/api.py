"""Bounded HTTP client; credentials never reach the dashboard."""
from urllib.parse import urlsplit
import asyncio
import aiohttp

class CratebaseError(Exception):
    """Cratebase is unreachable or rejected the request."""

class CratebaseAuthError(CratebaseError):
    """Invalid owner API key."""

def normalize_url(value):
    parsed = urlsplit(value.strip())
    if parsed.scheme not in ("http", "https") or not parsed.hostname or parsed.username or parsed.password or parsed.query or parsed.fragment or parsed.path.rstrip("/") not in ("", "/web"):
        raise ValueError("Use the Cratebase server address, e.g. http://192.168.1.10:5874")
    return f"{parsed.scheme}://{parsed.netloc}"

class CratebaseClient:
    def __init__(self, session, url, key):
        self.session = session
        self.url = normalize_url(url)
        self._key = key

    async def request(self, method, path, *, data=None, params=None):
        try:
            async with self.session.request(method, self.url + "/api/home-assistant/" + path,
                    json=data, params=params, headers={"Authorization": "Bearer " + self._key},
                    timeout=aiohttp.ClientTimeout(total=20), allow_redirects=False) as response:
                if response.status == 401:
                    raise CratebaseAuthError("Cratebase API key rejected")
                if response.status == 403:
                    raise CratebaseError("This action is not permitted for the selected source")
                if response.status != 200:
                    raise CratebaseError(f"Cratebase HTTP {response.status}")
                if response.content_length and response.content_length > 2_000_000:
                    raise CratebaseError("Cratebase reply too large")
                body = await response.content.read(2_000_001)
                if len(body) > 2_000_000:
                    raise CratebaseError("Cratebase reply too large")
                import json
                return json.loads(body)
        except (aiohttp.ClientError, asyncio.TimeoutError, ValueError) as err:
            raise CratebaseError("Cratebase connection failed") from err

    async def state(self):
        data = await self.request("GET", "state")
        if not isinstance(data, dict) or "trackId" not in data or not isinstance(data.get("tags"), list) or not isinstance(data.get("playing"), bool):
            raise CratebaseError("This server does not provide the Cratebase player API")
        return data

    async def catalog(self):
        return await self.request("GET", "catalog")

    async def control(self, action, **values):
        return await self.request("POST", "control", data={"action": action, **values})

    async def browse(self, node=None, search=None):
        params = {}
        if node:
            params["node"] = node
        if search is not None:
            params["search"] = search
        return await self.request("GET", "library", params=params)

    async def play(self, node):
        return await self.request("POST", "play", data={"node": node})

    async def invitation(self):
        return await self.request("GET", "invitation")

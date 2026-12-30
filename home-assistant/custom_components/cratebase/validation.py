"""Use HA's schema engine (probatio on current HA; voluptuous on older installs)."""
try:
    import probatio as vol
except ImportError:
    import voluptuous as vol
Schema = getattr(vol, "Mapping", None) or vol.Schema

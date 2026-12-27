"""CyberNalar AI Engine — proses lokal yang hanya dapat dipanggil oleh aplikasi desktop (ADR-0010)."""

__version__ = "0.5.0"

# Versi kontrak IPC yang dilayani (contracts/ipc/v1). 1.1 dan 1.2 aditif terhadap 1.0.
CONTRACT_VERSIONS = ("1.0", "1.1", "1.2", "1.3", "1.4")

# Versi kontrak plug-in (docs/02 §4). Dinaikkan bila antarmuka di app/plugins/contracts.py berubah.
PLUGIN_API = 1

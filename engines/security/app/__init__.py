"""CyberNalar AI Engine — proses lokal yang hanya dapat dipanggil oleh aplikasi desktop (ADR-0010)."""

__version__ = "0.2.0"

# Versi kontrak IPC yang dilayani (contracts/ipc/v1). 1.1 aditif terhadap 1.0.
CONTRACT_VERSIONS = ("1.0", "1.1")

# Versi kontrak plug-in (docs/02 §4). Dinaikkan bila antarmuka di app/plugins/contracts.py berubah.
PLUGIN_API = 1

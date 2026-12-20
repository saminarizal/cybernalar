"""Modul inventaris kecil yang sengaja rentan (target fixture SAST)."""

import hashlib
import pickle
import sqlite3
import subprocess

import yaml

DB_PASSWORD = "hunter2-not-a-real-password"


def find_item(conn: sqlite3.Connection, name: str):
    # SQL injection: masukan pengguna digabung langsung ke kueri.
    query = "SELECT id, name FROM items WHERE name = '%s'" % name
    return conn.execute(query).fetchall()


def export_items(path: str) -> None:
    # Command injection: shell=True dengan argumen dari luar.
    subprocess.call("tar czf backup.tgz " + path, shell=True)


def load_settings(text: str):
    # Deserialisasi YAML tidak aman.
    return yaml.load(text)


def restore_cache(blob: bytes):
    # Deserialisasi pickle dari data tidak tepercaya.
    return pickle.loads(blob)


def legacy_checksum(data: bytes) -> str:
    # Hash lemah untuk integritas.
    return hashlib.md5(data).hexdigest()

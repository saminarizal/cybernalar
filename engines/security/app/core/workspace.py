"""Akar workspace dan resolusi path relatif yang aman (kontrak IPC `workspacePath`)."""

from __future__ import annotations

import re
import threading
from pathlib import Path, PurePosixPath

from app.core.problems import ProblemCode, ProblemError

_DRIVE = re.compile(r"^[A-Za-z]:")


class Workspace:
    """Akar workspace yang aktif. Ditetapkan oleh aplikasi desktop saat workspace dibuka."""

    def __init__(self, root: Path | None = None) -> None:
        self._lock = threading.Lock()
        self._root: Path | None = None
        if root is not None:
            self.set_root(root)

    @property
    def root(self) -> Path | None:
        with self._lock:
            return self._root

    def set_root(self, root: Path) -> Path:
        if not root.is_absolute():
            raise ProblemError(
                ProblemCode.VALIDATION_FAILED, 400, "The workspace root must be an absolute path."
            )
        resolved = root.resolve(strict=False)
        if not resolved.is_dir():
            raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, "Workspace root not found.")
        with self._lock:
            self._root = resolved
        return resolved

    def clear(self) -> None:
        with self._lock:
            self._root = None

    def resolve(self, relative: str) -> Path:
        """Path di dalam workspace; menolak path absolut, `..`, dan symlink yang keluar akar."""
        root = self.root
        if root is None:
            raise ProblemError(ProblemCode.WORKSPACE_NOT_SET, 409, "Open a workspace before importing.")
        text = relative.replace("\\", "/")
        if not text or text.startswith("/") or _DRIVE.match(text) or "\x00" in text:
            raise ProblemError(
                ProblemCode.PATH_OUTSIDE_WORKSPACE, 400, "The path must be relative to the workspace."
            )
        parts = PurePosixPath(text).parts
        if any(p == ".." for p in parts):
            raise ProblemError(ProblemCode.PATH_OUTSIDE_WORKSPACE, 400, "The path must not contain '..'.")
        candidate = root.joinpath(*parts)
        resolved = candidate.resolve(strict=False)
        if resolved != root and root not in resolved.parents:
            raise ProblemError(ProblemCode.PATH_OUTSIDE_WORKSPACE, 400, "The path leaves the workspace.")
        return resolved

    def relative(self, path: Path) -> str:
        root = self.root
        if root is None:
            raise ProblemError(ProblemCode.WORKSPACE_NOT_SET, 409)
        return path.resolve(strict=False).relative_to(root).as_posix()

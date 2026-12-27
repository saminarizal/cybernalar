"""Penyimpan job dalam memori dengan idempotensi, pembatalan, batas waktu, dan status bertahap.

Engine tidak menyimpan hasil impor secara permanen: aplikasi desktop adalah penulis tunggal
database (ADR-0012). Job selesai disimpan sementara (paling banyak `max_retained`) agar .NET
dapat mengambil hasil atau mengulang permintaan dengan `job_id` yang sama.
"""

from __future__ import annotations

import threading
import time
from collections import OrderedDict
from collections.abc import Callable
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass, field
from typing import Any, Literal

from app.core.problems import ProblemCode, ProblemError, problem
from app.importers.base import CancelToken, ImportErrorCode

JobStatus = Literal["queued", "running", "succeeded", "failed", "cancelled"]
Stage = Literal[
    "reading",
    "validating",
    "normalizing",
    "correlating",
    "analyzing",
    "narrating",
    "indexing",
    "downloading",
    "installing",
    "scanning",
    "collecting",
]
TERMINAL = frozenset({"succeeded", "failed", "cancelled"})
CONTRACT = "1.4"


@dataclass(slots=True)
class Job:
    job_id: str
    kind: str
    request_sha256: str
    status: JobStatus = "queued"
    stage: Stage | None = None
    done: int = 0
    total: int | None = None
    result: dict[str, Any] | None = None
    result_ref: dict[str, Any] | None = None
    error: dict[str, Any] | None = None
    cancel: CancelToken = field(default_factory=CancelToken)
    version: int = 0
    timeout_s: float | None = None
    created: float = field(default_factory=time.monotonic)

    def snapshot(self) -> dict[str, Any]:
        body: dict[str, Any] = {"contract": CONTRACT, "job_id": self.job_id, "status": self.status}
        if self.stage is not None:
            body["stage"] = self.stage
        if self.status in {"running", "queued"} or self.total is not None or self.done:
            body["progress"] = {"done": self.done, "total": self.total}
        if self.result is not None:
            body["result"] = self.result
        if self.result_ref is not None:
            body["result_ref"] = self.result_ref
        if self.error is not None:
            body["error"] = self.error
        return body


class JobContext:
    """Antarmuka yang dilihat pekerja: tahap, kemajuan, dan pembatalan."""

    def __init__(self, store: JobStore, job: Job) -> None:
        self._store = store
        self.job = job

    @property
    def cancel(self) -> CancelToken:
        return self.job.cancel

    def stage(self, stage: Stage, total: int | None = None) -> None:
        self.job.cancel.raise_if_cancelled()
        self._store._update(self.job, stage=stage, done=0, total=total)

    def progress(self, done: int, total: int | None) -> None:
        self._store._update(self.job, done=done, total=total)


Worker = Callable[[JobContext], tuple[dict[str, Any] | None, dict[str, Any] | None]]


class JobStore:
    def __init__(self, max_workers: int = 2, max_retained: int = 64, timeout_s: float = 120.0) -> None:
        self._lock = threading.Condition()
        self._jobs: OrderedDict[str, Job] = OrderedDict()
        self._executor = ThreadPoolExecutor(max_workers=max_workers, thread_name_prefix="cn-job")
        self._max_retained = max_retained
        self.timeout_s = timeout_s

    def submit(
        self, job_id: str, kind: str, request_sha256: str, worker: Worker, timeout_s: float | None = None
    ) -> tuple[Job, bool]:
        """Mengembalikan (job, dibuat_baru). Permintaan ulang dengan isi sama bersifat idempoten."""
        with self._lock:
            existing = self._jobs.get(job_id)
            if existing is not None:
                if existing.request_sha256 != request_sha256:
                    raise ProblemError(
                        ProblemCode.CONFLICT, 409, "job_id is already used for another request."
                    )
                return existing, False
            job = Job(job_id=job_id, kind=kind, request_sha256=request_sha256, timeout_s=timeout_s)
            self._jobs[job_id] = job
            self._evict()
        self._executor.submit(self._run, job, worker)
        return job, True

    def get(self, job_id: str) -> Job:
        with self._lock:
            job = self._jobs.get(job_id)
        if job is None:
            raise ProblemError(
                ProblemCode.NOT_FOUND, 404, "Unknown job, or it has already been dropped from memory."
            )
        return job

    def cancel(self, job_id: str) -> Job:
        job = self.get(job_id)
        if job.status not in TERMINAL:
            job.cancel.cancel(ImportErrorCode.CANCELLED)
            if job.status == "queued":
                self._finish(job, "cancelled", error=problem(ProblemCode.CANCELLED, 499))
        return job

    def wait_change(self, job: Job, version: int, timeout: float) -> int:
        """Menunggu versi job berubah (untuk SSE). Mengembalikan versi terbaru."""
        with self._lock:
            self._lock.wait_for(lambda: job.version != version, timeout=timeout)
            return job.version

    def shutdown(self) -> None:
        with self._lock:
            jobs = list(self._jobs.values())
        for job in jobs:
            job.cancel.cancel()
        self._executor.shutdown(wait=False, cancel_futures=True)

    # ------------------------------------------------------------ internal

    def _evict(self) -> None:
        while len(self._jobs) > self._max_retained:
            oldest = next((k for k, j in self._jobs.items() if j.status in TERMINAL), None)
            if oldest is None:
                return
            del self._jobs[oldest]

    def _update(self, job: Job, **changes: Any) -> None:
        with self._lock:
            for key, value in changes.items():
                setattr(job, key, value)
            job.version += 1
            self._lock.notify_all()

    def _finish(
        self,
        job: Job,
        status: JobStatus,
        *,
        result: dict[str, Any] | None = None,
        result_ref: dict[str, Any] | None = None,
        error: dict[str, Any] | None = None,
    ) -> None:
        with self._lock:
            if job.status in TERMINAL:
                return
            job.status = status
            job.result, job.result_ref, job.error = result, result_ref, error
            job.version += 1
            self._lock.notify_all()

    def _run(self, job: Job, worker: Worker) -> None:
        if job.cancel.cancelled:
            self._finish(job, "cancelled", error=problem(ProblemCode.CANCELLED, 499))
            return
        timer = threading.Timer(
            job.timeout_s or self.timeout_s, job.cancel.cancel, args=(ImportErrorCode.TIMEOUT,)
        )
        timer.daemon = True
        timer.start()
        self._update(job, status="running")
        try:
            result, result_ref = worker(JobContext(self, job))
        except ProblemError as exc:
            status: JobStatus = "cancelled" if exc.code is ProblemCode.CANCELLED else "failed"
            error = problem(exc.code, exc.status, exc.detail, retriable=exc.retriable)
            self._finish(job, status, error=error)
        except Exception:  # pragma: no cover - jaring pengaman; detail tidak dikirim (bisa memuat data)
            self._finish(
                job,
                "failed",
                error=problem(ProblemCode.INTERNAL, 500, "Unexpected error while processing the job."),
            )
        else:
            self._finish(job, "succeeded", result=result, result_ref=result_ref)
        finally:
            timer.cancel()

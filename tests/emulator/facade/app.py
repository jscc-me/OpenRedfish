#!/usr/bin/env python3
"""Test-only Redfish session facade.

The DMTF Redfish Interface Emulator emulates a resource tree, not an
authentication service: it has no conformant SessionService collection (POST
returns 404). This sidecar adds exactly the session semantics OpenRedfish needs to
prove its zero-orphaned-session invariant, and proxies every other request to the
emulator unchanged.

It is NOT production code and is never shipped in the module:

  * credentials are accepted without verification (any non-empty pair works);
  * sessions live in memory and die with the process;
  * it binds to loopback in compose and has no TLS.

It also compensates for two known emulator divergences so Tier 2 can assert the
real contract: /rest/v1 prefixes are rewritten to /redfish/v1, and the legacy
top-level TaskService link is renamed to the DMTF Tasks property.
"""

from __future__ import annotations

import argparse
import itertools
import json
import os
import secrets
import threading
import time
from typing import Any

import requests
from flask import Flask, Response, jsonify, request

app = Flask(__name__)

UPSTREAM = os.environ.get("UPSTREAM", "http://127.0.0.1:5000").rstrip("/")
SESSIONS: dict[str, dict[str, Any]] = {}
SESSION_LOCK = threading.Lock()
SESSION_IDS = itertools.count(1)

HOP_BY_HOP = {
    "connection",
    "keep-alive",
    "proxy-authenticate",
    "proxy-authorization",
    "te",
    "trailers",
    "transfer-encoding",
    "upgrade",
    "content-length",
    "content-encoding",
}


def _error(status: int, code: str, message: str):
    return (
        jsonify(
            {
                "error": {
                    "code": code,
                    "message": message,
                    "@Message.ExtendedInfo": [
                        {"MessageId": code, "Message": message}
                    ],
                }
            }
        ),
        status,
    )


def _current_session() -> dict[str, Any] | None:
    token = request.headers.get("X-Auth-Token", "")
    if not token:
        return None
    with SESSION_LOCK:
        return SESSIONS.get(token)


def _require_token() -> tuple[dict[str, Any] | None, Any]:
    session = _current_session()
    if session is None:
        return None, _error(401, "Base.1.0.NoValidSession", "A valid session token is required.")
    return session, None


def _session_document(record: dict[str, Any]) -> dict[str, Any]:
    return {
        "@odata.type": "#Session.v1_9_0.Session",
        "@odata.id": f"/redfish/v1/SessionService/Sessions/{record['Id']}",
        "Id": record["Id"],
        "Name": record["UserName"],
        "UserName": record["UserName"],
    }


def _find_by_id(session_id: str) -> dict[str, Any] | None:
    with SESSION_LOCK:
        for record in SESSIONS.values():
            if record["Id"] == session_id:
                return record
    return None


def _rewrite_string(value: str) -> str:
    return value.replace("/rest/v1", "/redfish/v1")


def _rewrite(value: Any, root: bool = False) -> Any:
    if isinstance(value, str):
        return _rewrite_string(value)
    if isinstance(value, list):
        return [_rewrite(item) for item in value]
    if isinstance(value, dict):
        result: dict[str, Any] = {}
        for key, item in value.items():
            new_key = _rewrite_string(key)
            if (
                root
                and new_key == "TaskService"
                and isinstance(item, dict)
                and "@odata.id" in item
            ):
                new_key = "Tasks"
            result[new_key] = _rewrite(item)
        return result
    return value


def _proxy(method: str, path: str) -> Response:
    url = f"{UPSTREAM}{path}"
    headers = {
        key: value
        for key, value in request.headers.items()
        if key.lower() not in HOP_BY_HOP
        and key.lower() not in {"host", "x-auth-token", "accept-encoding"}
    }

    try:
        upstream = requests.request(
            method,
            url,
            headers=headers,
            data=request.get_data(),
            params=request.args,
            timeout=20,
            allow_redirects=True,
        )
    except requests.RequestException as exc:  # pragma: no cover - transport failure
        return _error(502, "Base.1.0.InternalError", f"Upstream emulator failed: {exc}")

    content_type = upstream.headers.get("Content-Type", "")
    if "application/json" in content_type:
        try:
            payload = _rewrite(upstream.json(), root=path in {"/redfish/v1", "/redfish/v1/"})
            response = Response(
                json.dumps(payload),
                status=upstream.status_code,
                content_type="application/json",
            )
        except ValueError:
            response = Response(
                upstream.content,
                status=upstream.status_code,
                content_type=content_type,
            )
    else:
        response = Response(
            upstream.content,
            status=upstream.status_code,
            content_type=content_type or None,
        )

    location = upstream.headers.get("Location")
    if location:
        response.headers["Location"] = _rewrite_string(location)

    return response


@app.get("/health")
def health():
    return jsonify(status="ok", sessions=len(SESSIONS), upstream=UPSTREAM)


@app.route("/redfish/v1")
@app.route("/redfish/v1/")
def service_root():
    # Many BMCs allow an anonymous read of the service root; mirror that so the
    # anonymous discovery path can be tested through the facade too.
    return _proxy("GET", request.path)


@app.post("/redfish/v1/SessionService/Sessions")
def create_session():
    payload = request.get_json(silent=True) or {}
    username = payload.get("UserName") or payload.get("username")
    password = payload.get("Password") or payload.get("password")

    if not username or not password:
        return _error(
            400,
            "Base.1.0.PropertyMissing",
            "UserName and Password are required to create a session.",
        )

    session_id = f"S{next(SESSION_IDS)}"
    token = secrets.token_hex(16)
    record = {
        "Id": session_id,
        "UserName": username,
        "Token": token,
        "Created": time.time(),
    }

    with SESSION_LOCK:
        SESSIONS[token] = record

    response = jsonify(_session_document(record))
    response.status_code = 201
    response.headers["X-Auth-Token"] = token
    response.headers["Location"] = f"/redfish/v1/SessionService/Sessions/{session_id}"
    return response


@app.get("/redfish/v1/SessionService/Sessions")
def list_sessions():
    _, failure = _require_token()
    if failure:
        return failure

    with SESSION_LOCK:
        records = list(SESSIONS.values())

    return jsonify(
        {
            "@odata.type": "#SessionCollection.SessionCollection",
            "@odata.id": "/redfish/v1/SessionService/Sessions",
            "Name": "Session Collection",
            "Members@odata.count": len(records),
            "Members": [
                {"@odata.id": f"/redfish/v1/SessionService/Sessions/{record['Id']}"}
                for record in records
            ],
        }
    )


@app.get("/redfish/v1/SessionService/Sessions/<session_id>")
def get_session(session_id: str):
    _, failure = _require_token()
    if failure:
        return failure

    record = _find_by_id(session_id)
    if record is None:
        return _error(404, "Base.1.0.ResourceMissingAtURI", "Session does not exist.")
    return jsonify(_session_document(record))


@app.delete("/redfish/v1/SessionService/Sessions/<session_id>")
def delete_session(session_id: str):
    _, failure = _require_token()
    if failure:
        return failure

    with SESSION_LOCK:
        token = next(
            (key for key, record in SESSIONS.items() if record["Id"] == session_id),
            None,
        )
        if token is not None:
            del SESSIONS[token]

    if token is None:
        return _error(404, "Base.1.0.ResourceMissingAtURI", "Session does not exist.")

    return Response(status=204)


@app.route(
    "/redfish/v1/<path:path>",
    methods=["GET", "POST", "PATCH", "PUT", "DELETE", "HEAD"],
)
def proxy_authenticated(path: str):
    _, failure = _require_token()
    if failure:
        return failure
    return _proxy(request.method, f"/redfish/v1/{path}")


def main() -> None:
    global UPSTREAM

    parser = argparse.ArgumentParser(description="Test-only Redfish session facade.")
    parser.add_argument("--port", type=int, default=int(os.environ.get("PORT", "5001")))
    parser.add_argument("--upstream", default=UPSTREAM)
    args = parser.parse_args()
    UPSTREAM = args.upstream.rstrip("/")

    app.run(host="0.0.0.0", port=args.port, debug=False, threaded=True)


if __name__ == "__main__":
    main()

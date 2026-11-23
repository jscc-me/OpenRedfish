#!/usr/bin/env python3
"""Container/CI healthcheck for the Redfish Interface Emulator.

Kept dependency-free (standard library only) so it can run inside the emulator
image before any project code is installed.
"""

from __future__ import annotations

import json
import sys
import urllib.error
import urllib.request

# The emulator routes the canonical URI with a trailing slash; Flask answers the
# slash-less form with a 308 redirect, which is not a useful health signal.
DEFAULT_URL = "http://127.0.0.1:5000/redfish/v1/"


def main() -> int:
    url = sys.argv[1] if len(sys.argv) > 1 else DEFAULT_URL
    try:
        with urllib.request.urlopen(url, timeout=5) as response:
            if response.status != 200:
                print(f"unhealthy: HTTP {response.status} from {url}", file=sys.stderr)
                return 1
            payload = json.loads(response.read().decode("utf-8"))
    except (urllib.error.URLError, TimeoutError, json.JSONDecodeError, OSError) as error:
        print(f"unhealthy: {error} ({url})", file=sys.stderr)
        return 1

    if "@odata.id" not in payload or "RedfishVersion" not in payload:
        print(f"unhealthy: response from {url} is not a ServiceRoot", file=sys.stderr)
        return 1

    print(f"healthy: RedfishVersion {payload['RedfishVersion']} at {url}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

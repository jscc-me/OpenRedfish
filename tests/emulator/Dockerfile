# syntax=docker/dockerfile:1
#
# DMTF Redfish Interface Emulator, pinned to an immutable upstream commit.
# The upstream image ships unpinned requirements; we install a locked set so the
# Tier 2 environment is reproducible across machines and CI.
FROM python:3.13-slim

ARG EMULATOR_REF=5f51d8ac48e46665a2a85242434f125aa7b25172
ARG EMULATOR_REPO=https://github.com/dmtf/Redfish-Interface-Emulator.git

RUN apt-get update \
    && apt-get install --no-install-recommends -y git ca-certificates \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /opt/redfish-emulator

# Fetch exactly the pinned commit. GitHub allows fetching a reachable SHA by
# want; a corporate mirror that disallows it needs a clone-plus-checkout fallback.
RUN git init -q . \
    && git remote add origin "${EMULATOR_REPO}" \
    && git fetch --depth 1 origin "${EMULATOR_REF}" \
    && git checkout -q FETCH_HEAD \
    && rm -rf .git \
    && test -f emulator.py

COPY requirements.lock.txt /tmp/requirements.lock.txt
RUN pip install --no-cache-dir --upgrade pip \
    && pip install --no-cache-dir -r /tmp/requirements.lock.txt

# Project-owned assets: healthcheck now, Swordfish/PDU/CDU mockup overlays in Phase 4.
COPY healthcheck.py /opt/redfish-emulator/healthcheck.py
COPY overlay/ /opt/redfish-emulator/overlay/

ENV PYTHONUNBUFFERED=1
EXPOSE 5000

HEALTHCHECK --interval=5s --timeout=5s --start-period=15s --retries=12 \
    CMD ["python", "/opt/redfish-emulator/healthcheck.py"]

ENTRYPOINT ["python", "emulator.py"]

# syntax=docker/dockerfile:1
#
# Test-only session facade for the DMTF emulator. Build context is tests/emulator.
FROM python:3.13-slim

WORKDIR /app

COPY requirements.lock.txt /tmp/requirements.lock.txt
RUN pip install --no-cache-dir --disable-pip-version-check -r /tmp/requirements.lock.txt

COPY facade/app.py /app/app.py

ENV PYTHONUNBUFFERED=1
EXPOSE 5001

HEALTHCHECK --interval=5s --timeout=5s --start-period=10s --retries=12 \
    CMD ["python", "-c", "import urllib.request,sys; sys.exit(0 if urllib.request.urlopen('http://127.0.0.1:5001/health', timeout=3).status == 200 else 1)"]

ENTRYPOINT ["python", "/app/app.py"]

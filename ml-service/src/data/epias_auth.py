"""EPİAŞ Transparency Platform authentication (TGT).

Run directly to test the connection:
    python ml-service/src/data/epias_auth.py
"""

import os
from pathlib import Path

import requests
from dotenv import load_dotenv

TGT_URL = "https://giris.epias.com.tr/cas/v1/tickets"

# .env lives in the repo root: ml-service/src/data -> 3 levels up
REPO_ROOT = Path(__file__).resolve().parents[3]


def get_tgt(username: str, password: str, timeout: int = 30) -> str:
    """Request a Ticket Granting Ticket (valid ~2 hours) and return it."""
    response = requests.post(
        TGT_URL,
        data={"username": username, "password": password},
        headers={"Accept": "text/plain"},
        timeout=timeout,
    )
    response.raise_for_status()

    tgt = response.text.strip()
    if not tgt.startswith("TGT-"):
        raise RuntimeError(f"Unexpected TGT response: {tgt[:50]!r}")
    return tgt


def load_credentials() -> tuple[str, str]:
    load_dotenv(REPO_ROOT / ".env")
    username = os.getenv("EPIAS_USERNAME")
    password = os.getenv("EPIAS_PASSWORD")
    if not username or not password:
        raise RuntimeError("EPIAS_USERNAME / EPIAS_PASSWORD missing in .env")
    return username, password


if __name__ == "__main__":
    user, pwd = load_credentials()
    try:
        ticket = get_tgt(user, pwd)
    except requests.HTTPError as err:
        print(f"Login failed: HTTP {err.response.status_code}")
        raise SystemExit(1)
    # Never print the full ticket; it works like a password for 2 hours.
    print(f"OK - TGT received ({ticket[:10]}...)")

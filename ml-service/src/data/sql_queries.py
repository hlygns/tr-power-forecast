"""Load named queries from the .sql files in the repo's sql/ folder.

A file can hold several queries; each starts with a line "-- name: <id>".
"""

import re
from pathlib import Path

from sqlalchemy import TextClause, text

SQL_DIR = Path(__file__).resolve().parents[3] / "sql"


def load_queries(filename: str) -> dict[str, TextClause]:
    """Return {query_name: query} for one .sql file.

    Queries are wrapped in sqlalchemy.text() so that a literal '%'
    (e.g. LIKE 'Ramazan%') is not mistaken for a driver placeholder.
    """
    content = (SQL_DIR / filename).read_text(encoding="utf-8")
    parts = re.split(r"^-- name:\s*(\w+)\s*$", content, flags=re.MULTILINE)
    # parts = [header, name1, body1, name2, body2, ...]
    return {name: text(body.strip().rstrip(";")) for name, body in zip(parts[1::2], parts[2::2])}

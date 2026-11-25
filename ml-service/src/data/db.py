"""PostgreSQL connection and upsert helper."""

import os
from pathlib import Path

import pandas as pd
from dotenv import load_dotenv
from sqlalchemy import MetaData, Table, create_engine
from sqlalchemy.dialects.postgresql import insert
from sqlalchemy.engine import Engine

REPO_ROOT = Path(__file__).resolve().parents[3]


def get_engine() -> Engine:
    """Create a SQLAlchemy engine from the POSTGRES_* values in .env."""
    load_dotenv(REPO_ROOT / ".env")
    user = os.environ["POSTGRES_USER"]
    password = os.environ["POSTGRES_PASSWORD"]
    db = os.environ["POSTGRES_DB"]
    host = os.getenv("POSTGRES_HOST", "localhost")
    port = os.getenv("POSTGRES_PORT", "5432")
    return create_engine(f"postgresql+psycopg://{user}:{password}@{host}:{port}/{db}")


def upsert_dataframe(df: pd.DataFrame, table_name: str, key_columns: list[str], engine: Engine) -> int:
    """Insert rows; if a row with the same key exists, update it instead.

    This makes loading idempotent: running the same load twice does not
    create duplicates. Returns the number of rows sent.
    """
    if df.empty:
        return 0

    table = Table(table_name, MetaData(), autoload_with=engine)
    records = df.to_dict(orient="records")
    stmt = insert(table)
    update_cols = {c: stmt.excluded[c] for c in df.columns if c not in key_columns}
    stmt = stmt.on_conflict_do_update(index_elements=key_columns, set_=update_cols)

    with engine.begin() as conn:  # one transaction: all rows or none
        conn.execute(stmt, records)
    return len(records)

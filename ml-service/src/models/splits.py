"""Time-based train / validation / test split.

Never shuffle: the model must always be evaluated on a period that comes
AFTER the data it was trained on, exactly like in real life.
"""

import pandas as pd

# Local (Türkiye) dates, inclusive
TRAIN_END = pd.Timestamp("2024-12-31")
VALID_START, VALID_END = pd.Timestamp("2025-01-01"), pd.Timestamp("2025-06-30")
TEST_START = pd.Timestamp("2025-07-01")  # until the last available day


def assign_split(date_tr: pd.Series) -> pd.Series:
    """Return 'train', 'valid' or 'test' for each local date."""
    d = pd.to_datetime(date_tr)
    return pd.Series(
        pd.cut(
            d,
            bins=[pd.Timestamp.min, TRAIN_END, VALID_END, pd.Timestamp.max],
            labels=["train", "valid", "test"],
        ).astype(str),
        index=date_tr.index,
    )

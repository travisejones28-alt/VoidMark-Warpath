-- Kill Board (Warpath 3.13.0+): one row per Warpath install per period.
-- period is 'w:YYYY-MM-DD' (the week's Tuesday reset, UTC date) or 'all'.
-- Stored: the in-game name the player shows on the board and their kill numbers. No IPs.
CREATE TABLE IF NOT EXISTS killboard (
  install_id   TEXT NOT NULL,
  period       TEXT NOT NULL,
  name         TEXT NOT NULL,
  kills        INTEGER NOT NULL,
  unique_kills INTEGER NOT NULL,
  deaths       INTEGER,
  best_streak  INTEGER NOT NULL,
  top_zone     TEXT,
  updated_at   TEXT NOT NULL,
  PRIMARY KEY (install_id, period)
);
CREATE INDEX IF NOT EXISTS killboard_period_kills ON killboard (period, kills DESC);

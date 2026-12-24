CREATE TABLE IF NOT EXISTS presets (
  id TEXT PRIMARY KEY,
  name TEXT NOT NULL,
  author TEXT NOT NULL,
  ini TEXT NOT NULL,
  hash TEXT NOT NULL UNIQUE,
  who TEXT NOT NULL,
  created INTEGER NOT NULL,
  likes INTEGER NOT NULL DEFAULT 0,
  downloads INTEGER NOT NULL DEFAULT 0,
  reports INTEGER NOT NULL DEFAULT 0,
  hidden INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS presets_new ON presets (hidden, created);
CREATE INDEX IF NOT EXISTS presets_top ON presets (hidden, likes);
CREATE INDEX IF NOT EXISTS presets_who ON presets (who, created);
CREATE TABLE IF NOT EXISTS likes (preset TEXT NOT NULL, client TEXT NOT NULL, PRIMARY KEY (preset, client));
CREATE TABLE IF NOT EXISTS reports (preset TEXT NOT NULL, client TEXT NOT NULL, PRIMARY KEY (preset, client));
-- Stream setup: one-time drop box between the website and the game. d is locked in the browser; the code to open it never reaches the server.
CREATE TABLE IF NOT EXISTS setups (id TEXT PRIMARY KEY, d TEXT, taken INTEGER NOT NULL DEFAULT 0, who TEXT NOT NULL, created INTEGER NOT NULL);
CREATE INDEX IF NOT EXISTS setups_created ON setups (created);
-- Who is playing right now, for the number on the website. who can't be turned back into an address, and a row is deleted minutes after the player stops.
CREATE TABLE IF NOT EXISTS here (who TEXT PRIMARY KEY, until INTEGER NOT NULL);
-- Who shared a preset in the last hour (scrambled internet address), so nobody can flood the list.
CREATE TABLE IF NOT EXISTS sharing (who TEXT NOT NULL, created INTEGER NOT NULL);

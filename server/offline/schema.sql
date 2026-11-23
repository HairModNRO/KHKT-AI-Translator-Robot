CREATE TABLE phrases (
  id INTEGER PRIMARY KEY,
  vi TEXT NOT NULL,
  en TEXT NOT NULL,
  vi_norm TEXT NOT NULL,
  en_norm TEXT NOT NULL,
  source TEXT NOT NULL,
  weight REAL NOT NULL
);
CREATE INDEX phrases_vi_norm ON phrases(vi_norm);
CREATE INDEX phrases_en_norm ON phrases(en_norm);
CREATE VIRTUAL TABLE phrases_fts USING fts5(vi_norm, en_norm, content='phrases', content_rowid='id', tokenize='trigram');

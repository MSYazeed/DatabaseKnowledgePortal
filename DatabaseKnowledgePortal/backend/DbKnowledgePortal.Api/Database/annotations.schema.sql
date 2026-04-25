-- SQLite schema for persisted table annotations.
-- This script mirrors the startup initialization performed by SqliteAnnotationService.

CREATE TABLE IF NOT EXISTS annotations (
    id TEXT PRIMARY KEY,
    object_id TEXT NOT NULL,
    schema_name TEXT NOT NULL,
    table_name TEXT NOT NULL,
    title TEXT NOT NULL,
    description TEXT NOT NULL,
    notes TEXT NOT NULL,
    domain TEXT NOT NULL,
    is_deprecated INTEGER NOT NULL,
    tags_json TEXT NOT NULL,
    created_at_utc TEXT NOT NULL,
    updated_at_utc TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_annotations_schema_table
    ON annotations (schema_name, table_name);

CREATE INDEX IF NOT EXISTS idx_annotations_updated
    ON annotations (updated_at_utc DESC);

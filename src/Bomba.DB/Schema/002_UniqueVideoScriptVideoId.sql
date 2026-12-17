-- Deduplicates VideoScripts by VideoId (keeping the row with the most chunks)
-- and adds the unique index required by the ingestion upsert.
-- Run once against existing databases before ingesting new videos.

BEGIN;

WITH ranked AS (
    SELECT v."Id",
           ROW_NUMBER() OVER (
               PARTITION BY v."VideoId"
               ORDER BY (SELECT COUNT(*) FROM "ScriptChunks" c WHERE c."VideoScriptId" = v."Id") DESC,
                        v."Id"
           ) AS rn
    FROM "VideoScripts" v
)
DELETE FROM "ScriptChunks"
WHERE "VideoScriptId" IN (SELECT "Id" FROM ranked WHERE rn > 1);

WITH ranked AS (
    SELECT v."Id",
           ROW_NUMBER() OVER (
               PARTITION BY v."VideoId"
               ORDER BY (SELECT COUNT(*) FROM "ScriptChunks" c WHERE c."VideoScriptId" = v."Id") DESC,
                        v."Id"
           ) AS rn
    FROM "VideoScripts" v
)
DELETE FROM "VideoScripts" v
USING ranked r
WHERE v."Id" = r."Id" AND r.rn > 1;

CREATE UNIQUE INDEX IF NOT EXISTS "IX_VideoScripts_VideoId"
    ON "VideoScripts" ("VideoId");

COMMIT;

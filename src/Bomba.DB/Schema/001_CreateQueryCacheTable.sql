CREATE TABLE IF NOT EXISTS "QueryCacheEntries" (
    "NormalizedQuery" VARCHAR(200) NOT NULL,
    "ScriptChunkId" UUID NOT NULL,
    "CreatedAt" TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW(),
    "LastAccessedAt" TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW(),
    "AccessCount" INTEGER NOT NULL DEFAULT 1,
    CONSTRAINT "PK_QueryCacheEntries" PRIMARY KEY ("NormalizedQuery")
);

CREATE INDEX IF NOT EXISTS "IX_QueryCacheEntries_AccessCount" 
    ON "QueryCacheEntries" ("AccessCount" DESC);

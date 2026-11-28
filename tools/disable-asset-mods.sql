UPDATE playsets_mods
SET enabled = 0
WHERE modId IN (
    SELECT id
    FROM mods
    WHERE pdxId IN (140690, 147728, 131635, 126620)
);

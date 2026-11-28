SELECT
    pm.playsetId,
    pm.modId,
    pm.enabled,
    pm.position,
    m.pdxId,
    m.source,
    m.displayName,
    m.dirPath
FROM playsets_mods AS pm
JOIN mods AS m ON m.id = pm.modId
ORDER BY pm.position, m.rowid;

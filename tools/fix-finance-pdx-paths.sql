UPDATE mods
SET dirPath = CASE pdxId
    WHEN 900001 THEN 'C:\Users\蔡杨坤\AppData\LocalLow\Colossal Order\Cities Skylines II\.cache\Mods\pdx_mods\900001_1'
    WHEN 900002 THEN 'C:\Users\蔡杨坤\AppData\LocalLow\Colossal Order\Cities Skylines II\.cache\Mods\pdx_mods\900002_1'
    ELSE dirPath
END
WHERE pdxId IN (900001, 900002);

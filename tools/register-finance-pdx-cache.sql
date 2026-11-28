UPDATE mods
SET
    source = 'pdx',
    pdxId = CASE name
        WHEN 'FinanceExchange' THEN 900001
        WHEN 'CitizenFinance' THEN 900002
        ELSE pdxId
    END,
    status = 'ready_to_play',
    metadataStatus = 'applied',
    metadataVersion = '1.0.0',
    isMetadataApplied = 1,
    state = 'published',
    keepLatest = 1,
    requiredVersion = '1.6.*',
    os = 'Windows',
    arch = 'Any',
    tags = '["Code Mod"]'
WHERE name IN ('FinanceExchange', 'CitizenFinance');

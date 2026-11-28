UPDATE mods
SET
    displayName = name,
    version = '1.0.0',
    tags = '["Code Mod"]',
    requiredVersion = '1.6.*',
    arch = 'Any',
    os = 'Windows',
    status = 'ready_to_play',
    metadataStatus = 'applied',
    metadataVersion = '1.0.0',
    isMetadataApplied = 1,
    state = 'published'
WHERE source = 'local';

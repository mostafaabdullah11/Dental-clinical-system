-- Owner decisions 2026-11-13 (catalog rules only; no case, record or price is touched, and the stored codes and values are unchanged):
--   * Fixed and Removable Prosthetics are recorded on teeth only: at least one tooth, never an area ("area":"none").
--   * Cleaning and cosmetic procedures cover the whole mouth: no tooth and no area is chosen; the case is stored with the existing
--     full-mouth area ("teeth":"none","area":"fullMouth").
--   * Orthodontics may select several of upper arch / lower arch / appliance in one case ("areas", kind "multi"); the appliance
--     type is asked when the appliance is one of them.
-- Cases recorded earlier keep their teeth / area / details as stored and stay readable: the rules apply to what is entered from now on.
UPDATE clinical.procedure_types SET option_definition =
    '{"teeth":"required","area":"none","fields":[{"name":"material","kind":"enum","values":["PorcelainPFM","Zirconia","Emax"],"required":true}]}'
WHERE code = 'FixedProsthetics';

UPDATE clinical.procedure_types SET option_definition =
    '{"teeth":"required","area":"none","fields":[{"name":"type","kind":"enum","values":["Complete","Partial"],"required":true},{"name":"material","kind":"enum","values":["FlexibleAcrylic","StandardAcrylic"],"required":true}]}'
WHERE code = 'RemovableProsthetics';

UPDATE clinical.procedure_types SET option_definition = '{"teeth":"none","area":"fullMouth","fields":[]}'
WHERE code IN ('ScalingCleaning', 'DeepCleaning', 'Polishing');

UPDATE clinical.procedure_types SET option_definition =
    '{"teeth":"none","area":"fullMouth","fields":[{"name":"quality","kind":"enum","values":["Basic","HighQuality"],"required":true}]}'
WHERE code = 'LaserBleaching';

UPDATE clinical.procedure_types SET option_definition =
    '{"teeth":"none","fields":[{"name":"areas","kind":"multi","values":["UpperArch","LowerArch","Appliance"],"required":true},{"name":"appliance_type","kind":"text","requiredWhen":{"field":"areas","contains":"Appliance"},"allowedWhen":{"field":"areas","contains":"Appliance"}}]}'
WHERE code = 'Orthodontics';

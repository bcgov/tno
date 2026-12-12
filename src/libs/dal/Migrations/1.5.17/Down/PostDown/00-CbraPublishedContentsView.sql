-- Recreates the view dropped in PreDown, unchanged (definition from 1.3.16).
CREATE OR REPLACE VIEW public.vw_cbra_published_contents AS
SELECT DISTINCT
  c.id
  , c.source
  , c.source_id
  , c.series_id
  , c.media_type_id
  , c.published_on
  , COALESCE(ss.name, '') AS series_name
FROM content c
LEFT JOIN source s ON c.source_id = s.id
LEFT JOIN series ss ON c.series_id = ss.id
JOIN (
    SELECT unnest(string_to_array(setting.value::TEXT, ','::TEXT)::INTEGER[]) AS media_type_id
    FROM setting
    WHERE setting.name::text = 'CBRAReportMediaTypeIds'::TEXT
  ) m ON c.media_type_id = m.media_type_id
WHERE ((ss.id IS NOT NULL AND ss.is_cbra_source = true)
  OR (ss.id IS NULL AND s.is_cbra_source = true))
AND c.status = 2;

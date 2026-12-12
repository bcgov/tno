-- vw_cbra_published_contents reads setting.value, and Postgres cannot change the type of a column a view
-- depends on. Drop the view here; PostUp recreates it once setting.value is text.
DROP VIEW IF EXISTS public.vw_cbra_published_contents;

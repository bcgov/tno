-- vw_cbra_published_contents reads setting.value; drop it so setting.value can go back to varchar(500).
-- PostDown recreates it.
DROP VIEW IF EXISTS public.vw_cbra_published_contents;

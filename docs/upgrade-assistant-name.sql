-- The assistant is now called "MOSA AI" (new stores get that name by default).
-- Stores that already exist keep the name they saved, so this renames the ones that still use the old defaults
-- ("Trợ lý AI") or the earlier test name ("Khang", "Khang AI"). A name an owner chose on purpose is not touched.
-- Run once in SSMS, as the owner login, against your database (LVTN). Safe to re-run. No setup step is needed: no table changed.
-- A store owner can still change the name any time under Dashboard > AI assistant.
SET XACT_ABORT ON;
EXEC sys.sp_set_session_context @key = N'bypass_rls', @value = N'on', @read_only = 0;

SELECT t.slug, c.assistant_name AS name_before
FROM dbo.ai_configs c JOIN dbo.tenants t ON t.id = c.tenant_id
WHERE c.assistant_name LIKE N'Khang%' OR c.assistant_name = N'Trợ lý AI';

UPDATE dbo.ai_configs SET assistant_name = N'MOSA AI'
WHERE assistant_name LIKE N'Khang%' OR assistant_name = N'Trợ lý AI';
SELECT @@ROWCOUNT AS stores_renamed;

-- The store owner's own guidance text may still call the assistant "Khang" (the model then introduces itself with that name).
-- Show the stores concerned, then replace the old name in the text.
SELECT t.slug, LEFT(c.instructions, 200) AS instructions_before
FROM dbo.ai_configs c JOIN dbo.tenants t ON t.id = c.tenant_id
WHERE c.instructions LIKE N'%Khang%';

UPDATE dbo.ai_configs
SET instructions = REPLACE(REPLACE(instructions, N'Khang AI', N'MOSA AI'), N'Khang', N'MOSA AI')
WHERE instructions LIKE N'%Khang%';
SELECT @@ROWCOUNT AS guidance_texts_changed;

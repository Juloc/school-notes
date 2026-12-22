-- School tasks (homework, longer papers with steps, learning, tests) are rows like the notes: an owner, a history, a place in the order of changes.
-- The iPad app does not know the kind yet: /api/v1 neither gives nor takes it (SyncService).
alter table entities drop constraint entities_kind_check;
alter table entities add constraint entities_kind_check check (kind in ('subject', 'notebook', 'page', 'stroke', 'grade', 'card', 'object', 'task'));

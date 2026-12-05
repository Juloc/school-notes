-- Shares in the sync, and writing together (PLAN-1.0 H1, H2). Additive only.
-- A share may now allow writing ('write'); the rows of a shared notebook stay the owner's, and every change says who made it (changed_by), also in the earlier versions.
-- revoked_seq is the place in the order of changes at which a share was taken back: the recipient's pull then tells her device that the notebook is gone (one record).
alter table shares drop constraint shares_mode_check;
alter table shares add constraint shares_mode_check check (mode in ('read', 'write'));
alter table shares add column revoked_seq bigint;

alter table entities add column changed_by uuid;
alter table entity_history add column changed_by uuid;

create or replace function entities_keep_history() returns trigger language plpgsql as $$
begin
    if (old.parent_id, old.payload, old.deleted) is distinct from (new.parent_id, new.payload, new.deleted) then
        insert into entity_history (kind, entity_id, parent_id, payload, deleted, owner_id, valid_from, valid_to, changed_by)
        values (old.kind, old.id, old.parent_id, old.payload, old.deleted, old.owner_id, old.changed_at, now(), old.changed_by);
        new.changed_at := now();
    end if;
    return new;
end;
$$;

-- Resetting a notebook to an earlier state (PLAN-1.0 A6, owner's decision of 28.11.2026). The server keeps every earlier version of a row for thirty days: when a row
-- changes or is deleted, its old version goes into entity_history with the time it stood (from changed_at to valid_to). The state of a notebook at a moment is read
-- from both tables; resetting writes new changes, so it syncs like any other change and can itself be reset.
-- Additive only: entities gets one empty column (rows from before this migration have no time and count as "always there"), nothing is rewritten, and pull and push
-- answer exactly as before.
alter table entities add column changed_at timestamptz;
alter table entities alter column changed_at set default now();

create table entity_history (
    id bigserial primary key,
    kind text not null,
    entity_id uuid not null,
    parent_id uuid,
    payload jsonb,
    deleted boolean not null,
    owner_id uuid,
    -- when this version began (null: before this migration) and when it was replaced
    valid_from timestamptz,
    valid_to timestamptz not null
);
create index entity_history_parent on entity_history (parent_id, kind) where parent_id is not null;
create index entity_history_entity on entity_history (kind, entity_id);
create index entity_history_valid_to on entity_history (valid_to);
create index entity_history_owner on entity_history (owner_id);
create index entities_changed on entities (parent_id, changed_at) where changed_at is not null;

-- When a notebook was reset: a reset is a moment of its own, so the state just before it can always be chosen again (the reset is undone by resetting).
create table notebook_resets (
    notebook_id uuid not null,
    owner_id uuid,
    at timestamptz not null
);
create index notebook_resets_notebook on notebook_resets (notebook_id, at);

-- Only a change of the content counts (parent, payload, deleted); giving rows an owner or a new seq alone is no new version.
create function entities_keep_history() returns trigger language plpgsql as $$
begin
    if (old.parent_id, old.payload, old.deleted) is distinct from (new.parent_id, new.payload, new.deleted) then
        insert into entity_history (kind, entity_id, parent_id, payload, deleted, owner_id, valid_from, valid_to)
        values (old.kind, old.id, old.parent_id, old.payload, old.deleted, old.owner_id, old.changed_at, now());
        new.changed_at := now();
    end if;
    return new;
end;
$$;

create trigger entities_history before update on entities for each row execute function entities_keep_history();

-- The timetable of a person from Untis (docs/ARCHITECTURE.md 8). Every row has an owner.
-- calendar_events gets the owner: empty stays the feed of the installation (the iCal link), which belongs to the person the shared token was written down for. Two people of one class have the same
-- lessons, so the owner is part of the key.
alter table calendar_events add column owner_id uuid, add column code text, add column room_name text, add column change text;
alter table calendar_events drop constraint calendar_events_pkey;
create unique index calendar_events_key on calendar_events (source, uid, starts_at, owner_id) nulls not distinct;
create index calendar_events_owner on calendar_events (owner_id, starts_at);

-- One connection of a person. key_sealed is the secret of the QR code, sealed with the key of the server (outside the database) and bound to this row; the rest says where to ask and how the fetching goes.
-- last_error is a word of ours (key_refused, unreachable, ...), never the service's text. next_try is empty when nothing more is fetched until the person connects anew.
create table untis_connections (
    owner_id uuid primary key,
    server text not null,
    school text not null,
    user_name text not null,
    key_sealed text not null,
    element_id bigint not null,
    element_type text not null,
    connected_at timestamptz not null,
    last_attempt timestamptz,
    last_success timestamptz,
    last_error text,
    failures integer not null default 0,
    next_try timestamptz,
    next_kind integer not null default 0,
    shift_seconds integer not null default 0
);

create index untis_connections_due on untis_connections (next_try) where next_try is not null;

create table untis_homework (
    owner_id uuid not null,
    id bigint not null,
    subject text,
    assigned_on date not null,
    due_on date not null,
    body text not null,
    remark text,
    done boolean not null default false,
    primary key (owner_id, id)
);

create table untis_exams (
    owner_id uuid not null,
    id bigint not null,
    starts_at timestamptz not null,
    ends_at timestamptz not null,
    subject text,
    name text not null,
    body text,
    primary key (owner_id, id)
);

create table untis_messages (
    owner_id uuid not null,
    id bigint not null,
    day date not null,
    title text not null,
    body text not null,
    primary key (owner_id, id)
);

-- Deleting a person deletes their connection (with the key), their events, homework, exams and messages, in the very statement of the delete (the stopgap trigger of 0017, extended).
create or replace function junotes_before_delete_person() returns trigger language plpgsql as $$
begin
    if exists (select 1 from entities where owner_id = old.id) or exists (select 1 from assets where owner_id = old.id) then
        raise exception 'person.has_notes' using errcode = 'JN001';
    end if;
    update device_tokens set revoked_at = now() where person_id = old.id and revoked_at is null;
    delete from pairing_codes where person_id = old.id;
    delete from untis_connections where owner_id = old.id;
    delete from calendar_events where owner_id = old.id;
    delete from untis_homework where owner_id = old.id;
    delete from untis_exams where owner_id = old.id;
    delete from untis_messages where owner_id = old.id;
    return old;
end;
$$;

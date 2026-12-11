-- STOPGAP for base BeforeDeletePerson (C-14, docs/BASE-MOVE.md). The base (1.x) has no hook before it deletes a person, and its delete runs in a service that
-- cannot be wrapped, also when it is run again under /confirm. A trigger on the delete itself is the one place all of those paths pass, in the same transaction.
--  - A person who still owns notebooks (any row of entities, deleted ones too) or files (assets) is not deleted: the statement fails with SQLSTATE JN001 and
--    nothing is changed (the middleware PersonDeleteVeto turns that into 409 person.has_notes).
--  - Any other person is deleted, and in the same statement their device tokens are revoked and their pairing codes dropped, so a token of a deleted person never works.
-- The trigger sits on the base's table "users" only when the base has made it (the base migrates first at start; a bare test database has no such table). The start
-- checks that the trigger exists (PersonDeleteVeto.EnsureInstalledAsync), so a server never runs without it. Removed again when the base offers BeforeDeletePerson.
create or replace function junotes_before_delete_person() returns trigger language plpgsql as $$
begin
    if exists (select 1 from entities where owner_id = old.id) or exists (select 1 from assets where owner_id = old.id) then
        raise exception 'person.has_notes' using errcode = 'JN001';
    end if;
    update device_tokens set revoked_at = now() where person_id = old.id and revoked_at is null;
    delete from pairing_codes where person_id = old.id;
    return old;
end;
$$;

do $$
begin
    if to_regclass('users') is not null then
        drop trigger if exists junotes_before_delete_person on users;
        create trigger junotes_before_delete_person before delete on users for each row execute function junotes_before_delete_person();
    end if;
end;
$$;

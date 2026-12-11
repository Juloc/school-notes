# Moving JuNotes.Frontend to base 1.0

Written by `scripts/migrate-1.0.sh` (base 0.3.4 to 2.0.0-dev.1). The database does not change: the migrations stand as they are, so the old version can be started again from the old branch. A work note: it goes away when the move is done.

## What the script did

- base/ renewed: 0.3.4 -> 2.0.0-dev.1 (this working tree)
- global.json taken from the base (the SDK stands there)
- Directory.Packages.props merged: the base's versions for the base's packages; the app's own stay: coverlet.collector, Microsoft.NET.Test.Sdk, xunit, xunit.runner.visualstudio
- src/JuNotes.Frontend/JuNotes.Frontend.csproj: references Base.Ui, Base.Accounts and Base.Web
- JuNotes.slnx: the modules of base/ listed again
- folders in src/JuNotes.Frontend: Data, Logic, Service, Pages, Components, Texts, Assets (the layers; put a topic folder inside a layer that holds more than a few files: Service/Items/, Pages/Items/; Integrations/ and Workers/ only when the app has such code, decision 330 D)
- note: the project has no Migrations folder
- src/JuNotes.Frontend/JuNotes.Frontend.csproj: embeds Texts, Assets/app.css and the files beside the pages
- Assets/app.css: the app's colour (--accent-hue: 75;); the other rules of wwwroot/app.css are hand work (page styles)
- Texts/de.txt and Texts/en.txt written (357 and 357 texts)
- note: 2 text key(s) of the app are also keys of the base: see Texts below (the start stops on them until they are renamed)

## What is left, in this order

1. **The definition and the four calls.** Replace `Program.cs` by the app's definition (id, name, description, icon, roles with their permissions, migrations, settings) and the four calls of the base: `AddBase`, `StartBaseAsync`, `UseBase`, `MapBase`. The start app is the example: `samples/StartApp/StartAppHost.cs` in the base repository. Keep the migration set's name (see its `MigrationSet.FromAssembly` call today): the checksums of the applied scripts belong to it.
2. **Every endpoint becomes a service** (stubs below): the SQL moves as it is, into `Logic/` when it is a rule of more than one statement, else into the service; the input check becomes the service's `Validate`. Put each service, record and page in the topic folder of its subject (`Service/Items/`, `Data/Items/`, `Pages/Items/`) once a layer holds more than a few files; code that calls another system goes to `Integrations/`, a background or timed job to `Workers/` (the layout, decision 330 D; `check-app.sh` warns, from base 1.2 it fails). A JSON door stays only for a caller that is not a page.
3. **Every JavaScript page becomes a C# page** from the components (stubs below; look at `/base/catalog` of the running app). This is the real work. A page loads its data with one service call, then renders; it never writes SQL.
4. **`wwwroot/app.css` becomes page styles**: `Pages/<Name>/<Name>Page.css`, with the base's tokens and classes. Then remove `wwwroot/app.js`, the page scripts, `index.html` and `i18n/`.
5. **The texts**: look at the keys that changed (below), write the texts the new pages need into both files.
6. **The tests** are pointed at services and pages; add the rows of every list to `tests/JuNotes.Frontend.Tests/budget-seed.sql` and keep `PageBudgetTests` (from `new-app.sh`: copy `AppKit.cs`, `PageBudgetTests.cs` and `budget-seed.sql` from a fresh app).
7. **The walkthrough**: `scripts/walkthrough-seed.sql` and `scripts/walkthrough-pages.txt` for the new pages; `dev/screenshots.sh` `PAGES` with their addresses.
8. `base/tools/check.sh` until it says `check: green`; the CI workflow and the Dockerfile as `new-app.sh` writes them today (a database service for the tests).

## Roles today

Roles of the app (each gets its permissions in the new definition; `admin` holds all):

- `admin`
- `member`

## Endpoints to services

```csharp
// GET <unknown prefix of the group admin>/overview   (role today: admin)   src/JuNotes.Frontend/Api/AdminApi.cs:29
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadOverview : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group admin>/school/import   (role today: admin)   src/JuNotes.Frontend/Api/AdminApi.cs:54
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteSchoolImport : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group admin>/codex   (role today: admin)   src/JuNotes.Frontend/Api/AdminApi.cs:56
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadCodex : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group admin>/codex/login   (role today: admin)   src/JuNotes.Frontend/Api/AdminApi.cs:77
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteCodexLogin : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group admin>/codex/cancel   (role today: admin)   src/JuNotes.Frontend/Api/AdminApi.cs:91
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteCodexCancel : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group admin>/codex/logout   (role today: admin)   src/JuNotes.Frontend/Api/AdminApi.cs:97
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteCodexLogout : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// PUT <unknown prefix of the group admin>/codex/settings   (role today: admin)   src/JuNotes.Frontend/Api/AdminApi.cs:104
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class UpdateCodexSettings : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group admin>/profiles   (role today: admin)   src/JuNotes.Frontend/Api/AdminApi.cs:109
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadProfiles : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// PUT <unknown prefix of the group admin>/profiles/{key}   (role today: admin)   src/JuNotes.Frontend/Api/AdminApi.cs:117
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class UpdateProfile : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group admin>/profiles/{key}/reset   (role today: admin)   src/JuNotes.Frontend/Api/AdminApi.cs:128
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteProfilesReset : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group admin>/backups   (role today: admin)   src/JuNotes.Frontend/Api/AdminApi.cs:131
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadBackups : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group admin>/backups/run   (role today: admin)   src/JuNotes.Frontend/Api/AdminApi.cs:150
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteBackupsRun : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group admin>   (role today: admin)   src/JuNotes.Frontend/Api/AiHubApi.cs:20
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class Read : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group admin>/usage   (role today: admin)   src/JuNotes.Frontend/Api/AiHubApi.cs:37
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadUsage : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// PUT <unknown prefix of the group admin>   (role today: admin)   src/JuNotes.Frontend/Api/AiHubApi.cs:48
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class Update : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group admin>/key/remove   (role today: admin)   src/JuNotes.Frontend/Api/AiHubApi.cs:76
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteKeyRemove : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /me/ai/usage   (role today: any signed-in person)   src/JuNotes.Frontend/Api/AiHubApi.cs:92
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadMeAiUsage : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group admin>/settings   (role today: admin)   src/JuNotes.Frontend/Api/BackupSettingsApi.cs:25
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadSettings : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// PUT <unknown prefix of the group admin>/settings   (role today: admin)   src/JuNotes.Frontend/Api/BackupSettingsApi.cs:39
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class UpdateSettings : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group admin>/drive/connect   (role today: admin)   src/JuNotes.Frontend/Api/BackupSettingsApi.cs:68
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteDriveConnect : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// DELETE <unknown prefix of the group admin>/drive   (role today: admin)   src/JuNotes.Frontend/Api/BackupSettingsApi.cs:88
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class DeleteDrive : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/backup-drive/callback   (role today: any signed-in person)   src/JuNotes.Frontend/Api/BackupSettingsApi.cs:102
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class CallbackPath : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group admin>/devices   (role today: admin)   src/JuNotes.Frontend/Api/DevicesAdminApi.cs:27
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadDevices : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group admin>/people/{id:guid}/devices/revoke   (role today: admin)   src/JuNotes.Frontend/Api/DevicesAdminApi.cs:34
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WritePeopleDevicesRevoke : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group admin>/people/{id:guid}/notes   (role today: admin)   src/JuNotes.Frontend/Api/DevicesAdminApi.cs:46
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadPeopleNotes : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group admin>/people/{id:guid}/notes/purge   (role today: admin)   src/JuNotes.Frontend/Api/DevicesAdminApi.cs:51
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WritePeopleNotesPurge : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group admin>/shared-token   (role today: admin)   src/JuNotes.Frontend/Api/DevicesAdminApi.cs:87
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadSharedToken : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group admin>/shared-token/off   (role today: admin)   src/JuNotes.Frontend/Api/DevicesAdminApi.cs:89
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteSharedTokenOff : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group admin>/shared-token/on   (role today: admin)   src/JuNotes.Frontend/Api/DevicesAdminApi.cs:110
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteSharedTokenOn : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group devices>/pairing   (role today: any signed-in person)   src/JuNotes.Frontend/Api/DevicesApi.cs:35
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WritePairing : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group devices>/pairing/app   (role today: any signed-in person)   src/JuNotes.Frontend/Api/DevicesApi.cs:51
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WritePairingApp : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// DELETE <unknown prefix of the group devices>/{id:guid}   (role today: any signed-in person)   src/JuNotes.Frontend/Api/DevicesApi.cs:79
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class Delete : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group api>/people   (role today: any signed-in person)   src/JuNotes.Frontend/Api/SharesApi.cs:31
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadPeople : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group api>/notebooks/{id:guid}/shares   (role today: any signed-in person)   src/JuNotes.Frontend/Api/SharesApi.cs:36
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadNotebooksShares : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST <unknown prefix of the group api>/notebooks/{id:guid}/shares   (role today: any signed-in person)   src/JuNotes.Frontend/Api/SharesApi.cs:44
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteNotebooksShares : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// DELETE <unknown prefix of the group api>/shares/{id:guid}   (role today: any signed-in person)   src/JuNotes.Frontend/Api/SharesApi.cs:78
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class DeleteShare : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group shared>/notebooks/{id:guid}   (role today: any signed-in person)   src/JuNotes.Frontend/Api/SharesApi.cs:114
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadNotebook : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group shared>/notebooks/{id:guid}/pages   (role today: any signed-in person)   src/JuNotes.Frontend/Api/SharesApi.cs:124
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadNotebooksPages : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group shared>/pages/{id:guid}   (role today: any signed-in person)   src/JuNotes.Frontend/Api/SharesApi.cs:135
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadPage : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET <unknown prefix of the group shared>/assets/{id:guid}   (role today: any signed-in person)   src/JuNotes.Frontend/Api/SharesApi.cs:153
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadAsset : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/v1/status   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:209
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadStatus : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// DELETE /api/v1/device   (role today: unknown (the group secured has a filter or policy: src/JuNotes.Frontend/Api/V1Door.cs:215))   src/JuNotes.Frontend/Api/V1Door.cs:219
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class DeleteDevice : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/v1/sync/push   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:237
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteSyncPush : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/v1/sync/info   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:248
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadSyncInfo : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/v1/sync/pull   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:249
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadSyncPull : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/v1/notebooks/{id:guid}/history   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:253
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadNotebooksHistory : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/v1/notebooks/{id:guid}/reset   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:255
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteNotebooksReset : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/v1/school/status   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:273
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadSchoolStatus : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/v1/school/calendar   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:274
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadSchoolCalendar : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/v1/school/news   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:282
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadSchoolNews : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// PUT /api/v1/assets/{id:guid}   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:285
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class UpdateAsset : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/v1/assets/{id:guid}   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:309
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadAsset2 : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/v1/me/ai   (role today: unknown (the group secured has a filter or policy: src/JuNotes.Frontend/Api/V1Door.cs:215))   src/JuNotes.Frontend/Api/V1Door.cs:322
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadMeAi : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// PUT /api/v1/me/ai   (role today: unknown (the group secured has a filter or policy: src/JuNotes.Frontend/Api/V1Door.cs:215))   src/JuNotes.Frontend/Api/V1Door.cs:324
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class UpdateMeAi : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/v1/ai/profiles   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:337
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadAiProfiles : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/v1/ai/{task}   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:338
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteAi : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/v1/export/status   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:363
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadExportStatus : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/v1/export/paperless   (role today: any signed-in person)   src/JuNotes.Frontend/Api/V1Door.cs:365
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteExportPaperless : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/folders   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:42
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebFolders : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/notebooks   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:45
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebNotebooks : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/notebooks/{id:guid}   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:58
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebNotebook : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/notebooks/{id:guid}/pages   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:66
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebNotebooksPages : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/me/ai   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:75
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebMeAi : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// PUT /api/web/v1/me/ai   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:76
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class UpdateWebMeAi : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/export   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:92
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebExport : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/notebooks/{id:guid}/export   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:93
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebNotebooksExport : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/notebooks/{id:guid}/history   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:100
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebNotebooksHistory : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/web/v1/notebooks/{id:guid}/reset   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:103
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteWebNotebooksReset : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/pages/{id:guid}   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:121
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebPage : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/assets/{id:guid}   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:132
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebAsset : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/grades   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:143
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebGrades : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/cards   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:149
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebCards : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/web/v1/search   (role today: unknown (the group api has a filter or policy: src/JuNotes.Frontend/Api/WebApi.cs:36))   src/JuNotes.Frontend/Api/WebApi.cs:156
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadWebSearch : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /pages/{id:guid}/strokes   (role today: any signed-in person)   src/JuNotes.Frontend/Api/WriteApi.cs:58
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadPagesStrokes : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /pages/{id:guid}/strokes   (role today: any signed-in person)   src/JuNotes.Frontend/Api/WriteApi.cs:67
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WritePagesStrokes : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /pages/{id:guid}/strokes/remove   (role today: any signed-in person)   src/JuNotes.Frontend/Api/WriteApi.cs:123
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WritePagesStrokesRemove : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /Notes/{id:guid}   (role today: any signed-in person)   src/JuNotes.Frontend/Program.cs:127
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadNote : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /health/live   (role today: any signed-in person)   src/JuNotes.Frontend/Program.cs:137
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadHealthLive : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /health/ready   (role today: any signed-in person)   src/JuNotes.Frontend/Program.cs:138
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadHealthReady : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

## Pages to page classes

```csharp
// 0.x: '/'   src/JuNotes.Frontend/wwwroot/app.js:55
[Page("/", "TODO.permission")]
public sealed class HomePage : Page
{
    public override async ValueTask Load(PageContext c) { /* ONE service call; put the result into fields (a page never writes SQL) */ }
    public override void Define(PageBody page) { /* page.Title("TODO.title"); compose the page from components; nothing is awaited here */ }
}
```

```csharp
// 0.x: '/folder/:id'   src/JuNotes.Frontend/wwwroot/app.js:56
[Page("/folder/{id}", "TODO.permission")]
public sealed class FolderIdPage : Page
{
    public override async ValueTask Load(PageContext c) { /* ONE service call; put the result into fields (a page never writes SQL) */ }
    public override void Define(PageBody page) { /* page.Title("TODO.title"); compose the page from components; nothing is awaited here */ }
}
```

```csharp
// 0.x: '/notebook/:id'   src/JuNotes.Frontend/wwwroot/app.js:57
[Page("/notebook/{id}", "TODO.permission")]
public sealed class NotebookIdPage : Page
{
    public override async ValueTask Load(PageContext c) { /* ONE service call; put the result into fields (a page never writes SQL) */ }
    public override void Define(PageBody page) { /* page.Title("TODO.title"); compose the page from components; nothing is awaited here */ }
}
```

```csharp
// 0.x: '/shared/notebook/:id'   src/JuNotes.Frontend/wwwroot/app.js:58
[Page("/shared/notebook/{id}", "TODO.permission")]
public sealed class SharedNotebookIdPage : Page
{
    public override async ValueTask Load(PageContext c) { /* ONE service call; put the result into fields (a page never writes SQL) */ }
    public override void Define(PageBody page) { /* page.Title("TODO.title"); compose the page from components; nothing is awaited here */ }
}
```

```csharp
// 0.x: '/shared/page/:id'   src/JuNotes.Frontend/wwwroot/app.js:59
[Page("/shared/page/{id}", "TODO.permission")]
public sealed class SharedPageIdPage : Page
{
    public override async ValueTask Load(PageContext c) { /* ONE service call; put the result into fields (a page never writes SQL) */ }
    public override void Define(PageBody page) { /* page.Title("TODO.title"); compose the page from components; nothing is awaited here */ }
}
```

```csharp
// 0.x: '/page/:id'   src/JuNotes.Frontend/wwwroot/app.js:60
[Page("/page/{id}", "TODO.permission")]
public sealed class PageIdPage : Page
{
    public override async ValueTask Load(PageContext c) { /* ONE service call; put the result into fields (a page never writes SQL) */ }
    public override void Define(PageBody page) { /* page.Title("TODO.title"); compose the page from components; nothing is awaited here */ }
}
```

```csharp
// 0.x: '/search/:q'   src/JuNotes.Frontend/wwwroot/app.js:61
[Page("/search/{q}", "TODO.permission")]
public sealed class SearchQPage : Page
{
    public override async ValueTask Load(PageContext c) { /* ONE service call; put the result into fields (a page never writes SQL) */ }
    public override void Define(PageBody page) { /* page.Title("TODO.title"); compose the page from components; nothing is awaited here */ }
}
```

```csharp
// 0.x: '/grades'   src/JuNotes.Frontend/wwwroot/app.js:62
[Page("/grades", "TODO.permission")]
public sealed class GradesPage : Page
{
    public override async ValueTask Load(PageContext c) { /* ONE service call; put the result into fields (a page never writes SQL) */ }
    public override void Define(PageBody page) { /* page.Title("TODO.title"); compose the page from components; nothing is awaited here */ }
}
```

```csharp
// 0.x: '/grades/:folder'   src/JuNotes.Frontend/wwwroot/app.js:63
[Page("/grades/{folder}", "TODO.permission")]
public sealed class GradesFolderPage : Page
{
    public override async ValueTask Load(PageContext c) { /* ONE service call; put the result into fields (a page never writes SQL) */ }
    public override void Define(PageBody page) { /* page.Title("TODO.title"); compose the page from components; nothing is awaited here */ }
}
```

```csharp
// 0.x: '/cards'   src/JuNotes.Frontend/wwwroot/app.js:64
[Page("/cards", "TODO.permission")]
public sealed class CardsPage : Page
{
    public override async ValueTask Load(PageContext c) { /* ONE service call; put the result into fields (a page never writes SQL) */ }
    public override void Define(PageBody page) { /* page.Title("TODO.title"); compose the page from components; nothing is awaited here */ }
}
```

```csharp
// 0.x: '/cards/:folder'   src/JuNotes.Frontend/wwwroot/app.js:65
[Page("/cards/{folder}", "TODO.permission")]
public sealed class CardsFolderPage : Page
{
    public override async ValueTask Load(PageContext c) { /* ONE service call; put the result into fields (a page never writes SQL) */ }
    public override void Define(PageBody page) { /* page.Title("TODO.title"); compose the page from components; nothing is awaited here */ }
}
```

```csharp
// 0.x: '/settings'   src/JuNotes.Frontend/wwwroot/app.js:66
[Page("/settings", "TODO.permission")]
public sealed class SettingsPage : Page
{
    public override async ValueTask Load(PageContext c) { /* ONE service call; put the result into fields (a page never writes SQL) */ }
    public override void Define(PageBody page) { /* page.Title("TODO.title"); compose the page from components; nothing is awaited here */ }
}
```

The base has pages of its own for the door, the account, devices, people, settings and connections: the cards of the 0.x settings page (`appearanceCard`, `securityCard`, `devicesCard`, `peopleCard`, `hubCard`) are not rewritten.

## Texts

Keys that changed (a key of a Texts file is lower case; search the new pages and the old scripts for the old names):

- `adm.accountDefault` -> `adm.account_default`
- `adm.aiOff` -> `adm.ai_off`
- `adm.backupDone` -> `adm.backup_done`
- `adm.backupNow` -> `adm.backup_now`
- `adm.backupText` -> `adm.backup_text`
- `adm.backupTitle` -> `adm.backup_title`
- `adm.backupsSub` -> `adm.backups_sub`
- `adm.bs.clientId` -> `adm.bs.client_id`
- `adm.bs.clientSecret` -> `adm.bs.client_secret`
- `adm.bs.connectTitle` -> `adm.bs.connect_title`
- `adm.bs.disconnectText` -> `adm.bs.disconnect_text`
- `adm.bs.disconnectTitle` -> `adm.bs.disconnect_title`
- `adm.bs.driveFailed` -> `adm.bs.drive_failed`
- `adm.bs.driveOk` -> `adm.bs.drive_ok`
- `adm.bs.fromEnv` -> `adm.bs.from_env`
- `adm.bs.googleApp` -> `adm.bs.google_app`
- `adm.bs.heldNone` -> `adm.bs.held_none`
- `adm.bs.heldUnreadable` -> `adm.bs.held_unreadable`
- `adm.bs.keepPassphrase` -> `adm.bs.keep_passphrase`
- `adm.bs.nasHint` -> `adm.bs.nas_hint`
- `adm.bs.notConnected` -> `adm.bs.not_connected`
- `adm.bs.passphraseHint` -> `adm.bs.passphrase_hint`
- `adm.bs.passphraseSet` -> `adm.bs.passphrase_set`
- `adm.bs.saveTitle` -> `adm.bs.save_title`
- `adm.bs.secretSet` -> `adm.bs.secret_set`
- `adm.claimFailed` -> `adm.claim_failed`
- `adm.codexMissing` -> `adm.codex_missing`
- `adm.codexMissingLong` -> `adm.codex_missing_long`
- `adm.codexOnServer` -> `adm.codex_on_server`
- `adm.codexSub` -> `adm.codex_sub`
- `adm.copiesEncrypted` -> `adm.copies_encrypted`
- `adm.deviceNote` -> `adm.device_note`
- `adm.deviceText` -> `adm.device_text`
- `adm.devicesN.one` -> `adm.devices_n.one`
- `adm.devicesN.other` -> `adm.devices_n.other`
- `adm.devicesSub` -> `adm.devices_sub`
- `adm.effortForTask` -> `adm.effort_for_task`
- `adm.effortLabel` -> `adm.effort_label`
- `adm.effortLikeGeneral` -> `adm.effort_like_general`
- `adm.effortNote` -> `adm.effort_note`
- `adm.failedShort` -> `adm.failed_short`
- `adm.fetchNow` -> `adm.fetch_now`
- `adm.hub.explainCodex` -> `adm.hub.explain_codex`
- `adm.hub.explainHub` -> `adm.hub.explain_hub`
- `adm.hub.hubCounts` -> `adm.hub.hub_counts`
- `adm.hub.keyHint` -> `adm.hub.key_hint`
- `adm.hub.keySet` -> `adm.hub.key_set`
- `adm.hub.keyUnreadable` -> `adm.hub.key_unreadable`
- `adm.hub.limitHint` -> `adm.hub.limit_hint`
- `adm.hub.modeCodex` -> `adm.hub.mode_codex`
- `adm.hub.modeHub` -> `adm.hub.mode_hub`
- `adm.hub.noUse` -> `adm.hub.no_use`
- `adm.hub.removeKey` -> `adm.hub.remove_key`
- `adm.hub.saveTitle` -> `adm.hub.save_title`
- `adm.hub.urlHint` -> `adm.hub.url_hint`
- `adm.hub.usageLine` -> `adm.hub.usage_line`
- `adm.hub.useHint` -> `adm.hub.use_hint`
- `adm.keyNone` -> `adm.key_none`
- `adm.keyNowhere` -> `adm.key_nowhere`
- `adm.keyTitle` -> `adm.key_title`
- `adm.keyWithCopies` -> `adm.key_with_copies`
- `adm.lastBackup` -> `adm.last_backup`
- `adm.lastOk` -> `adm.last_ok`
- `adm.limitLabel` -> `adm.limit_label`
- `adm.limitPlaceholder` -> `adm.limit_placeholder`
- `adm.modelAndEffort` -> `adm.model_and_effort`
- `adm.modelForTask` -> `adm.model_for_task`
- `adm.modelForTaskPlaceholder` -> `adm.model_for_task_placeholder`
- `adm.modelNote` -> `adm.model_note`
- `adm.modelPlaceholder` -> `adm.model_placeholder`
- `adm.noBackups` -> `adm.no_backups`
- `adm.noCopyYet` -> `adm.no_copy_yet`
- `adm.noPeople` -> `adm.no_people`
- `adm.noPlaces` -> `adm.no_places`
- `adm.notConnected` -> `adm.not_connected`
- `adm.notReady` -> `adm.not_ready`
- `adm.otherPlaces` -> `adm.other_places`
- `adm.peopleDevices` -> `adm.people_devices`
- `adm.peopleDevicesText` -> `adm.people_devices_text`
- `adm.profileSaved` -> `adm.profile_saved`
- `adm.profilesNote` -> `adm.profiles_note`
- `adm.profilesSub` -> `adm.profiles_sub`
- `adm.purgeDo` -> `adm.purge_do`
- `adm.purgeNext` -> `adm.purge_next`
- `adm.purgeNumbers` -> `adm.purge_numbers`
- `adm.purgeSure` -> `adm.purge_sure`
- `adm.purgeText` -> `adm.purge_text`
- `adm.purgeTitle` -> `adm.purge_title`
- `adm.requestsOf` -> `adm.requests_of`
- `adm.resetDefault` -> `adm.reset_default`
- `adm.resetDone` -> `adm.reset_done`
- `adm.resetText` -> `adm.reset_text`
- `adm.revokeAll` -> `adm.revoke_all`
- `adm.revokeText` -> `adm.revoke_text`
- `adm.revokeTitle` -> `adm.revoke_title`
- `adm.savedNext` -> `adm.saved_next`
- `adm.schoolOff` -> `adm.school_off`
- `adm.sharedToken` -> `adm.shared_token`
- `adm.signIn` -> `adm.sign_in`
- `adm.signOut` -> `adm.sign_out`
- `adm.signOutText` -> `adm.sign_out_text`
- `adm.signedIn` -> `adm.signed_in`
- `adm.signedOut` -> `adm.signed_out`
- `adm.signedOutDone` -> `adm.signed_out_done`
- `adm.signedOutLong` -> `adm.signed_out_long`
- `adm.tokAddressNote` -> `adm.tok_address_note`
- `adm.tokCannotPair` -> `adm.tok_cannot_pair`
- `adm.tokCode` -> `adm.tok_code`
- `adm.tokIntro` -> `adm.tok_intro`
- `adm.tokNeedsDevice` -> `adm.tok_needs_device`
- `adm.tokNoEnv` -> `adm.tok_no_env`
- `adm.tokNotSet` -> `adm.tok_not_set`
- `adm.tokOff` -> `adm.tok_off`
- `adm.tokOffDo` -> `adm.tok_off_do`
- `adm.tokOffText` -> `adm.tok_off_text`
- `adm.tokOffTitle` -> `adm.tok_off_title`
- `adm.tokOn` -> `adm.tok_on`
- `adm.tokOnDo` -> `adm.tok_on_do`
- `adm.tokOnText` -> `adm.tok_on_text`
- `adm.tokOnTitle` -> `adm.tok_on_title`
- `adm.tokSwitchedOff` -> `adm.tok_switched_off`
- `adm.tokSwitchedOn` -> `adm.tok_switched_on`
- `adm.tokUse.one` -> `adm.tok_use.one`
- `adm.tokUse.other` -> `adm.tok_use.other`
- `adm.tokUseNone` -> `adm.tok_use_none`
- `adm.usageNote` -> `adm.usage_note`
- `adm.withChatgpt` -> `adm.with_chatgpt`
- `adm.withKey` -> `adm.with_key`
- `applogin.doneText` -> `applogin.done_text`
- `applogin.notFresh` -> `applogin.not_fresh`
- `applogin.notFreshText` -> `applogin.not_fresh_text`
- `applogin.signInAgain` -> `applogin.sign_in_again`
- `dev.codeHint` -> `dev.code_hint`
- `dev.codeLabel` -> `dev.code_label`
- `dev.httpsOnly` -> `dev.https_only`
- `dev.lastSeen` -> `dev.last_seen`
- `dev.qrLabel` -> `dev.qr_label`
- `dev.removeAll` -> `dev.remove_all`
- `dev.removeAllText` -> `dev.remove_all_text`
- `dev.removeAllTitle` -> `dev.remove_all_title`
- `dev.removeText` -> `dev.remove_text`
- `dev.removeTitle` -> `dev.remove_title`
- `dev.validFor` -> `dev.valid_for`
- `lib.folderEmpty.text` -> `lib.folder_empty.text`
- `lib.folderEmpty.title` -> `lib.folder_empty.title`
- `lib.noHits.text` -> `lib.no_hits.text`
- `lib.noHits.title` -> `lib.no_hits.title`
- `lib.noPages.text` -> `lib.no_pages.text`
- `lib.noPages.title` -> `lib.no_pages.title`
- `lib.openPdf` -> `lib.open_pdf`
- `lib.pageN` -> `lib.page_n`
- `lib.pageOf` -> `lib.page_of`
- `lib.pagesFound` -> `lib.pages_found`
- `lib.scanAlt` -> `lib.scan_alt`
- `lib.searchNote` -> `lib.search_note`
- `lib.searchTitle` -> `lib.search_title`
- `lib.sharedBadge` -> `lib.shared_badge`
- `reset.sureText` -> `reset.sure_text`
- `share.allowWrite` -> `share.allow_write`
- `share.modeRead` -> `share.mode_read`
- `share.modeWrite` -> `share.mode_write`
- `share.noPeople` -> `share.no_people`
- `share.onlyRead` -> `share.only_read`
- `share.sharedWith` -> `share.shared_with`
- `shared.canWrite` -> `shared.can_write`
- `study.cardsSub` -> `study.cards_sub`
- `study.gradesNote` -> `study.grades_note`
- `study.gradesSub` -> `study.grades_sub`
- `study.noCards.text` -> `study.no_cards.text`
- `study.noCards.title` -> `study.no_cards.title`
- `study.noFolder` -> `study.no_folder`
- `study.noGrades.text` -> `study.no_grades.text`
- `study.noGrades.title` -> `study.no_grades.title`

**Keys the base has too** (the start stops with the key and both files named; rename the key in both Texts files and in every use, or write `#! override` on the line above the key in both files to replace the base's text on purpose). Proposed new name in the second column:

- `ai.title` -> `app.ai.title`   (the base's: `base/src/Base.Web/Texts/de.txt`)
- `ai.title` -> `app.ai.title`   (the base's: `base/src/Base.Web/Texts/en.txt`)

Lines that could not be converted (write them into both files by hand):

- `de.js:2: export default {`
- `de.js:360: };`
- `en.js:2: export default {`
- `en.js:360: };`

## Own colours, inline sizes and script tricks

A page of 1.0 takes its colours from the tokens, its sizes from classes, and has no inline style (SEC-02). Each hit needs a decision: a token, a class, or gone.

### Own colours (hex, rgb, hsl)

2 hit(s):

- `src/JuNotes.Frontend/wwwroot/pages/draw.js:8:const INK = ['#1d1d1f', '#1d2a8f', '#c0262d', '#2e7d32', '#ef6c00'];`
- `src/JuNotes.Frontend/wwwroot/pages/draw.js:9:const MARKER = '#ffe14d';`

### Inline sizes and styles (in scripts and pages; the sizes in app.css become page styles, step 4)

11 hit(s):

- `src/JuNotes.Frontend/wwwroot/pages/draw.js:26:    if (ink) ink.style.display = 'none';          // the canvas draws every stroke while writing, so the picture's own ink w`
- `src/JuNotes.Frontend/wwwroot/pages/draw.js:76:      canvas.style.touchAction = 'pan-y pinch-zoom';`
- `src/JuNotes.Frontend/wwwroot/pages/draw.js:202:      canvas.style.pointerEvents = 'none';             // no new strokes from here on`
- `src/JuNotes.Frontend/wwwroot/pages/draw.js:238:    b.style.background = color;`
- `src/JuNotes.Frontend/wwwroot/pages/library.js:109:  if (!board && view.width > 0 && view.height > 0) sheet.style.aspectRatio = `${view.width} / ${view.height}`;`
- `src/JuNotes.Frontend/wwwroot/pages/util.js:36:      el.style.backgroundImage = `url(${assets}/${cover.assetId})`;`
- `src/JuNotes.Frontend/wwwroot/pages/util.js:37:      el.style.backgroundSize = 'cover';`
- `src/JuNotes.Frontend/wwwroot/pages/util.js:38:      el.style.backgroundPosition = 'center';`
- `src/JuNotes.Frontend/wwwroot/pages/util.js:40:      el.style.background = cover.style === 'color' ? a : `linear-gradient(135deg, ${a}, ${b})`;`
- `src/JuNotes.Frontend/wwwroot/pages/util.js:50:  if (HEX.test(color || '')) el.style.background = color;`
- `src/JuNotes.Frontend/wwwroot/pages/util.js:80:    if (STYLE_PROPERTIES.includes(property) && !risky(value)) el.style.setProperty(property, value);`

### Script tricks (markup from text, timers, storage, eval)

7 hit(s):

- `src/JuNotes.Frontend/wwwroot/pages/admin.js:130:    const timer = setInterval(async () => {`
- `src/JuNotes.Frontend/wwwroot/pages/applogin.js:18:    const r = JSON.parse(sessionStorage.getItem(KEY) || 'null');`
- `src/JuNotes.Frontend/wwwroot/pages/applogin.js:24:  try { sessionStorage.setItem(KEY, JSON.stringify(r)); } catch { /* without storage the page says the app cannot be con`
- `src/JuNotes.Frontend/wwwroot/pages/applogin.js:40:  try { sessionStorage.removeItem(KEY); } catch { /* nothing to forget */ }`
- `src/JuNotes.Frontend/wwwroot/pages/applogin.js:46:  try { sessionStorage.removeItem(KEY); } catch { /* handled below */ }`
- `src/JuNotes.Frontend/wwwroot/pages/devices.js:72:    timer = setInterval(async () => {`
- `src/JuNotes.Frontend/wwwroot/pages/draw.js:206:      if (state.failed.size) { toast(t('write.unsaved'), { kind: 'danger' }); setTimeout(() => location.reload(), 2500); re`

## Tests

Tests that ask a 0.x address (they ask the new services and pages instead):

- `tests/JuNotes.Backend.Tests/AdminApiTests.cs:36:        private static Uri Url(string path) => new("/api/web/v1/admin" + path, UriKind.Relative);`
- `tests/JuNotes.Backend.Tests/AdminApiTests.cs:104:                var routes = Endpoints(host, "/api/web/v1/admin");`
- `tests/JuNotes.Backend.Tests/AdminApiTests.cs:111:                    Assert.True((await anonymous.SendAsync(Change(method, path.Replace("/api/web/v1/a`
- `tests/JuNotes.Backend.Tests/AdminApiTests.cs:112:                    Assert.True((await member.SendAsync(Change(method, path.Replace("/api/web/v1/admi`
- `tests/JuNotes.Backend.Tests/AdminApiTests.cs:118:                foreach (var (method, path, template) in Endpoints(host, "/api/web/v1").Where(route =`
- `tests/JuNotes.Backend.Tests/AiHubTests.cs:294:                var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/ai/quiz", UriKind`
- `tests/JuNotes.Backend.Tests/AiHubTests.cs:311:            var request = new HttpRequestMessage(method, new Uri("/api/web/v1/admin" + path, UriKind.Rel`
- `tests/JuNotes.Backend.Tests/AiHubTests.cs:455:            var mine = await ReadAsync(await scene.AdaWeb.SendAsync(new HttpRequestMessage(HttpMethod.Ge`
- `tests/JuNotes.Backend.Tests/AiHubTests.cs:458:            var cleos = await ReadAsync(await scene.CleoWeb.SendAsync(new HttpRequestMessage(HttpMethod.`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:46:            Assert.True((await ReadAsync(await DeviceAsync(host, adaDevice, HttpMethod.Get, "/api/v1/m`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:47:            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, adaDevice, HttpMethod.Get, "/api/`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:49:            var off = await DeviceAsync(host, adaDevice, HttpMethod.Put, "/api/v1/me/ai", """{"enabled`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:54:            var closed = await DeviceAsync(host, adaDevice, HttpMethod.Post, "/api/v1/ai/quiz", """{"t`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:57:            Assert.Equal(HttpStatusCode.Forbidden, (await DeviceAsync(host, adaDevice, HttpMethod.Get,`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:58:            Assert.False((await ReadAsync(await adaWeb.SendAsync(Web(HttpMethod.Get, "/api/web/v1/me/a`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:61:            Assert.True((await ReadAsync(await DeviceAsync(host, beaDevice, HttpMethod.Get, "/api/v1/m`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:62:            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, beaDevice, HttpMethod.Put, "/api/`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:63:            Assert.False((await ReadAsync(await adaWeb.SendAsync(Web(HttpMethod.Get, "/api/web/v1/me/a`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:66:            var list = await ReadAsync(await adaWeb.SendAsync(Web(HttpMethod.Get, "/api/web/v1/admin/d`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:72:            var on = await adaWeb.SendAsync(Web(HttpMethod.Put, "/api/web/v1/me/ai", """{"enabled":tru`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:74:            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, adaDevice, HttpMethod.Get, "/api/`
- `tests/JuNotes.Backend.Tests/AiSwitchTests.cs:75:            Assert.Equal(HttpStatusCode.BadRequest, (await adaWeb.SendAsync(Web(HttpMethod.Put, "/api/`
- `tests/JuNotes.Backend.Tests/ApiContractTests.cs:70:                var response = await host.Browser().GetAsync(Url("/api/v1/status"));`
- `tests/JuNotes.Backend.Tests/ApiContractTests.cs:93:                    (HttpMethod.Post, "/api/v1/sync/push"),`
- `tests/JuNotes.Backend.Tests/ApiContractTests.cs:94:                    (HttpMethod.Get, "/api/v1/sync/pull"),`
- `tests/JuNotes.Backend.Tests/ApiContractTests.cs:95:                    (HttpMethod.Get, "/api/v1/sync/info"),`
- `tests/JuNotes.Backend.Tests/ApiContractTests.cs:96:                    (HttpMethod.Get, "/api/v1/school/status"),`
- `tests/JuNotes.Backend.Tests/ApiContractTests.cs:97:                    (HttpMethod.Get, "/api/v1/school/calendar"),`
- `tests/JuNotes.Backend.Tests/ApiContractTests.cs:98:                    (HttpMethod.Get, "/api/v1/school/news"),`
- `tests/JuNotes.Backend.Tests/ApiContractTests.cs:99:                    (HttpMethod.Put, $"/api/v1/assets/{id}"),`

## What check-app.sh says now

Findings are what is left of the old layout; the file rules of 1.0 apply (the new rules are hints until the owner decides them).

```
Rules
  OPS-01   docker-compose.yml is missing
  I18N-01  the text 'ai.title' is in src/JuNotes.Frontend/Texts/de.txt and also in base/src/Base.Web/Texts/de.txt: give the app's text a new name (for example app.ai.title), or put '#! override' on the line above it to replace the base's text on purpose
  I18N-01  the text 'ai.title' is in src/JuNotes.Frontend/Texts/en.txt and also in base/src/Base.Web/Texts/en.txt: give the app's text a new name (for example app.ai.title), or put '#! override' on the line above it to replace the base's text on purpose
  CODE-07  src/JuNotes.Frontend/wwwroot/app.js is a leftover of 0.x (pages are C# now; remove it when the move is done)
  CODE-07  src/JuNotes.Frontend/wwwroot/i18n is a leftover of 0.x (pages are C# now; remove it when the move is done)
  CODE-07  src/JuNotes.Frontend/wwwroot/index.html is a leftover of 0.x (pages are C# now; remove it when the move is done)
  I18N-02  no text err.<code> in de.txt for: ai.value codex.logout_failed codex.no_code codex.unavailable cursor.stale profile.invalid reset.at settings.invalid write.board
  I18N-02  no text err.<code> in en.txt for: ai.value codex.logout_failed codex.no_code codex.unavailable cursor.stale profile.invalid reset.at settings.invalid write.board
  SVC-01   src/JuNotes.Backend/ has no folder: Pages/ (the layers are Data, Logic, Service, Pages; Logic as soon as a rule needs more than one statement)
  SVC-01   src/JuNotes.Integrations/ has no folder: Data/ Service/ Pages/ (the layers are Data, Logic, Service, Pages; Logic as soon as a rule needs more than one statement)
  SVC-01   src/JuNotes.Workers/ has no folder: Data/ Service/ Pages/ (the layers are Data, Logic, Service, Pages; Logic as soon as a rule needs more than one statement)
  WARN SVC-01 src/JuNotes.Backend/Ai/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/JuNotes.Backend/Backup/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/JuNotes.Backend/Database/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/JuNotes.Backend/Infrastructure/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/JuNotes.Backend/Library/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/JuNotes.Backend/School/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/JuNotes.Backend/Ai/HubRunner.cs uses an HTTP client: code that talks to another system lives in Integrations/
  WARN SVC-01 src/JuNotes.Backend/Backup/BackupDestinations.cs uses an HTTP client: code that talks to another system lives in Integrations/
  WARN SVC-01 src/JuNotes.Backend/Backup/GoogleDriveAuth.cs uses an HTTP client: code that talks to another system lives in Integrations/
  WARN SVC-01 src/JuNotes.Backend/School/FeedFetcher.cs uses an HTTP client: code that talks to another system lives in Integrations/
  WARN SVC-01 src/JuNotes.Backend/School/UntisClient.cs uses an HTTP client: code that talks to another system lives in Integrations/
  WARN SVC-01 src/JuNotes.Backend/Service/ServiceRegistration.cs uses an HTTP client: code that talks to another system lives in Integrations/
  WARN SVC-01 src/JuNotes.Backend/Backup/BackupWorker.cs is a background job: work without a request lives in Workers/
  WARN SVC-01 src/JuNotes.Backend/Library/HistoryWorker.cs is a background job: work without a request lives in Workers/
  WARN SVC-01 src/JuNotes.Backend/School/SchoolWorker.cs is a background job: work without a request lives in Workers/
  WARN SVC-01 src/JuNotes.Frontend/Admin/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/JuNotes.Frontend/Api/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/JuNotes.Frontend/Admin/BackupSettings.cs uses an HTTP client: code that talks to another system lives in Integrations/
  WARN SVC-01 src/JuNotes.Integrations/Codex/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/JuNotes.Integrations/Paperless/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/JuNotes.Integrations/Paperless/PaperlessClient.cs uses an HTTP client: code that talks to another system lives in Integrations/
  WARN SVC-01 src/JuNotes.Workers/*/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  CODE-05  src/JuNotes.Backend/Backup/BackupDestinations.cs:167,186,233,252,257 reads the system clock (DateTime.Now/UtcNow, DateTimeOffset.Now/UtcNow); take it from the TimeProvider
  CODE-05  src/JuNotes.Backend/Library/OpenFormatExport.cs:67 reads the system clock (DateTime.Now/UtcNow, DateTimeOffset.Now/UtcNow); take it from the TimeProvider
  CODE-05  src/JuNotes.Frontend/Api/V1Door.cs:398 reads the system clock (DateTime.Now/UtcNow, DateTimeOffset.Now/UtcNow); take it from the TimeProvider
  CODE-05  src/JuNotes.Frontend/Api/WebApi.cs:95 reads the system clock (DateTime.Now/UtcNow, DateTimeOffset.Now/UtcNow); take it from the TimeProvider
  DOC-02   README.md has no Install part (## Install)
  DOC-03   README.md has headings of a work log (## Aufbau): move them to docs/
  hint DOC-04: README.md has no screenshot yet (docs/screenshots/, made-up data)

22 layout warning(s): they do not fail now; with base 1.2 they are findings (docs/GUIDE.md, the layout of an app).
17 finding(s).
```

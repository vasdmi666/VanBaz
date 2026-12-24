using System.IO;
using System.Text;
using VanBaz;

internal static class V13Smoke
{
    public static void Run(string scratch, Action<bool, string> check)
    {
        string root = Path.Combine(scratch, "official-lists"); Directory.CreateDirectory(root);
        string personal = Path.Combine(root, "ibases.v8i"), shared = Path.Combine(root, "corporate.v8i"), cfg = Path.Combine(root, "1cestart.cfg");
        string Base(string id, string name, string folder = "/Work", string location = "D:\\Synthetic") => $"[{name}]\nID={id}\nConnect=File=\"{location}\";\nFolder={folder}\nVersion=8.3\nApp=Auto\n";
        File.WriteAllText(shared, "[Work]\nID=shared-group\nFolder=/\n" + Base("corp", "Corporate"));
        File.WriteAllText(cfg, "; ignored\nCommonInfoBases=\"corporate.v8i\"\nCommonInfoBases=corporate.v8i\n");
        File.WriteAllText(personal, "; preserve comment\n" + Base("own", "Personal") + "UnknownField=preserved\n", Encoding.Unicode);
        var initial = new Catalog { Bases = new() { new() { Id = "own", Name = "Old", Location = @"D:\Old", Favorite = true, Notes = "private-note", EnterpriseSecret = "encrypted-fixture" }, new() { Id = "local-only", Name = "Old local", Location = @"D:\Local" } } };
        var store = new CatalogStore(Path.Combine(root, "data")); store.Save(initial);
        OfficialListSession Load() => OfficialListSession.Load(personal, new[] { cfg });
        var session = Load(); var c = session.Refresh(initial); store.Save(c);
        check(session.Sources.Count == 2 && c.Bases.Count == 3 && c.Groups.Single().Path == "Work" && c.Bases.Single(b => b.Id == "own") is { Name: "Personal", Favorite: true, Notes: "private-note" }, "Official discovery, relative/repeated cfg source, groups and local-only records; favorites remain local");
        byte[] original = File.ReadAllBytes(personal), corporateBytes = File.ReadAllBytes(shared);
        var edit = c.Copy(); edit.Bases.Single(b => b.Id == "own").Favorite = false; edit.Bases.Single(b => b.Id == "own").Notes = "new-private-note";
        c = session.SaveChanges(c, edit, store);
        check(File.ReadAllBytes(personal).SequenceEqual(original) && store.Load().Bases.Single(b => b.Id == "own").Notes == "new-private-note", "Local-only edit leaves exact official bytes unchanged");
        edit = c.Copy(); edit.Groups.Add(new() { Id = "personal-group", Path = "My clients", Color = "#123456" });
        edit.Bases.Single(b => b.Id == "corp").Group = "My clients";
        c = session.SaveChanges(c, edit, store);
        var imported = V8iImporter.Read(personal);
        check(imported.Entries.Single(b => b.Id == "corp").V8iFields["External"] == "1" && imported.Groups.Any(g => g.Path == "My clients") && File.ReadAllBytes(shared).SequenceEqual(corporateBytes), "Corporate placement writes a personal External overlay, never the corporate file");
        File.WriteAllText(shared, "[Work]\nID=shared-group\nFolder=/\n" + Base("corp", "Corporate", location: "D:\\New corporate address"));
        session = Load(); c = session.Refresh(c); store.Save(c);
        check(c.Bases.Single(b => b.Id == "corp") is { Location: "D:\\New corporate address", Group: "My clients" }, "Corporate connection refresh keeps personal placement");
        edit = c.Copy(); edit.Bases.Single(b => b.Id == "own").Name = "Renamed"; edit.Bases.Single(b => b.Id == "own").Group = "My clients";
        edit.Bases.Add(new() { Id = "added", Name = "Added", Location = @"D:\New", Group = "My clients", Favorite = true, Notes = "never export", EnterpriseSecret = "private-secret" });
        c = session.SaveChanges(c, edit, store);
        string text = V8iImporter.ReadText(personal);
        check(text.Contains("[Renamed]") && text.Contains("[Added]") && text.Contains("UnknownField=preserved") && text.Contains("; preserve comment") && File.ReadAllBytes(personal).Take(2).SequenceEqual(new byte[] {255,254}) && !text.Contains("private") && !text.Contains("Favorite") && !text.Contains("never export"), "New registrations, names/groups write through; comments/encoding/unknown fields survive, local secrets do not leak");
        // The native starter changes the connection after our view was loaded.
        File.WriteAllText(personal, text.Replace("D:\\Synthetic", "D:\\NativeChanged"), Encoding.Unicode);
        edit = c.Copy(); edit.Bases.Single(b => b.Id == "own").Group = "Another group";
        c = session.SaveChanges(c, edit, store);
        check(c.Bases.Single(b => b.Id == "own") is { Location: "D:\\NativeChanged", Group: "Another group" }, "Unrelated concurrent official changes merge with the edited field");
        text = V8iImporter.ReadText(personal); File.WriteAllText(personal, text.Replace("[Renamed]", "[Native rename]"), Encoding.Unicode);
        edit = c.Copy(); edit.Bases.Single(b => b.Id == "own").Name = "Conflicting rename";
        byte[] conflictBytes = File.ReadAllBytes(personal), jsonBefore = File.ReadAllBytes(store.FilePath);
        bool rejected = false; try { session.SaveChanges(c, edit, store); } catch (IOException) { rejected = true; }
        check(rejected && File.ReadAllBytes(personal).SequenceEqual(conflictBytes) && File.ReadAllBytes(store.FilePath).SequenceEqual(jsonBefore), "Same-field concurrent edit rejects without changing either file");
        session = Load(); c = session.Refresh(c); store.Save(c);
        edit = c.Copy(); edit.Bases.Single(b => b.Id == "corp").Location = @"D:\Forbidden";
        rejected = false; try { session.SaveChanges(c, edit, store); } catch (InvalidOperationException) { rejected = true; }
        check(rejected && File.ReadAllBytes(personal).SequenceEqual(conflictBytes), "Corporate connection is read-only while personal placement remains editable");
        edit = c.Copy(); edit.Bases.RemoveAll(b => b.Id == "added"); c = session.SaveChanges(c, edit, store);
        check(!V8iImporter.Read(personal).Entries.Any(b => b.Id == "added") && !c.Bases.Any(b => b.Id == "added"), "Deleting an owned registration removes it from the official list");
        edit = c.Copy(); edit.Groups.Single(g => g.Id == "personal-group").Path = "Renamed group";
        foreach (var b in edit.Bases.Where(b => b.Group == "My clients")) b.Group = "Renamed group";
        c = session.SaveChanges(c, edit, store); imported = V8iImporter.Read(personal);
        check(imported.Groups.Single(g => g.Id == "personal-group").Path == "Renamed group" && imported.Entries.Single(b => b.Id == "corp").Group == "Renamed group" && c.Groups.Single(g => g.Id == "personal-group").Color == "#123456", "Renaming personal group updates native group and corporate placement while retaining local color");
        edit = c.Copy(); edit.Groups.RemoveAll(g => g.Id == "personal-group");
        foreach (var b in edit.Bases.Where(b => b.Group == "Renamed group")) b.Group = "";
        c = session.SaveChanges(c, edit, store); imported = V8iImporter.Read(personal);
        check(!imported.Groups.Any(g => g.Id == "personal-group") && imported.Entries.Single(b => b.Id == "corp").Group == "", "Removing personal group retains registrations and moves them to the root in the native list");
        // Removal elsewhere must not destroy private settings, including across restart/re-add.
        string saved = V8iImporter.ReadText(personal); var doc = V8iDocument.Parse(File.ReadAllBytes(personal)); var records = doc.Records; records.Remove("own"); File.WriteAllBytes(personal, doc.Render(records));
        c = Load().Refresh(c); store.Save(c); c = store.Load();
        check(!c.Bases.Any(b => b.Id == "own") && c.OfficialLists.DetachedBases["own"].Notes == "new-private-note", "Official removal disappears from view but keeps detached personal settings");
        File.WriteAllText(personal, saved, Encoding.Unicode); session = Load(); c = session.Refresh(c); store.Save(c);
        check(c.Bases.Single(b => b.Id == "own").Notes == "new-private-note", "Reappearing official ID restores its private settings after restart");
        original = File.ReadAllBytes(personal); jsonBefore = File.ReadAllBytes(store.FilePath);
        edit = c.Copy(); edit.Bases.Single(b => b.Id == "own").Name = "Interrupted";
        rejected = false; try { session.SaveChanges(c, edit, store, () => throw new IOException("injected write failure")); } catch (IOException) { rejected = true; }
        check(rejected && File.ReadAllBytes(personal).SequenceEqual(original) && File.ReadAllBytes(store.FilePath).SequenceEqual(jsonBefore) && FileRecovery.Pending(Path.Combine(store.Folder, "RecoveryOperations")).Count == 0, "Interrupted list/JSON write restores original exact bytes");
        File.Move(shared, shared + ".away"); rejected = false; try { Load(); } catch (FileNotFoundException) { rejected = true; }
        check(rejected && File.ReadAllBytes(store.FilePath).SequenceEqual(jsonBefore), "Missing corporate source is an error, not deletion of its bases");
        string fresh = Path.Combine(root, "fresh", "ibases.v8i"); var freshSession = OfficialListSession.Load(fresh, Array.Empty<string>());
        var freshStore = new CatalogStore(Path.Combine(root, "fresh-data")); var empty = freshSession.Refresh(new()); freshStore.Save(empty);
        var created = empty.Copy(); created.Bases.Add(new() { Name = "First", Location = @"D:\First" }); freshSession.SaveChanges(empty, created, freshStore);
        check(V8iImporter.Read(fresh).Entries.Single().Name == "First", "First registration creates a missing native list atomically");
        var orphan = Base("orphan", "Removed corporate") + "External=1\n"; File.WriteAllText(fresh, orphan);
        check(OfficialListSession.Load(fresh, Array.Empty<string>()).Refresh(new()).Bases.Count == 0, "Orphan External overlay does not resurrect a removed corporate registration");
        string bracketDir = Path.Combine(root, "brackets"); Directory.CreateDirectory(bracketDir);
        string bracketPersonal = Path.Combine(bracketDir, "ibases.v8i"), bracketSource = Path.Combine(bracketDir, "Default.v8i");
        File.WriteAllText(bracketSource, "[[CC]]\r\nID=grp-cc\r\nOrderInList=-1\r\nFolder=/\r\nOrderInTree=512\r\nExternal=1\r\n\r\n[[CC] Бухгалтерия]\r\nConnect=Srvr=\"10.10.11.4\";Ref=\"prod_CC_accounting\";\r\nID=base-cc-acc\r\nOrderInList=0\r\nFolder=/[CC]\r\nOrderInTree=256\r\nExternal=1\r\nApp=Auto\r\nWA=1\r\nVersion=8.3\r\n\r\n[[NBS] ЗУП ]\r\nConnect=Srvr=\"10.10.11.4\";Ref=\"prod_NBS_HRM\";\r\nID=base-nbs-hrm\r\nOrderInList=0.00000000475762137608575\r\nFolder=/\r\nOrderInTree=426.666666666667\r\nExternal=0\r\nApp=Auto\r\nWA=1\r\nVersion=8.3\r\nDefaultApp=ThickClient\r\n", new UTF8Encoding(true));
        var bracketSession = OfficialListSession.Load(bracketPersonal, Array.Empty<string>());
        var bracketStore = new CatalogStore(Path.Combine(bracketDir, "data"));
        var bracketCatalog = bracketSession.Refresh(new()); bracketStore.Save(bracketCatalog);
        var mergedCatalog = bracketCatalog.Copy();
        int importedCount = ListSourceService.Merge(mergedCatalog, ListSourceService.Read(new ListSource { Path = bracketSource, Platform = "Авто" }));
        bracketCatalog = bracketSession.SaveChanges(bracketCatalog, mergedCatalog, bracketStore);
        var reread = V8iImporter.Read(bracketPersonal);
        string exported = Path.Combine(bracketDir, "exported.v8i"); V8iImporter.Export(bracketCatalog, exported);
        var exportedRead = V8iImporter.Read(exported);
        bool newlineRejected = false;
        try { var badDoc = V8iDocument.Parse(File.ReadAllBytes(bracketPersonal)); var badRecs = badDoc.Records; badRecs["base-cc-acc"].Name = "Bad\nName"; badDoc.Render(badRecs); } catch (InvalidDataException) { newlineRejected = true; }
        check(importedCount == 2 && reread.Groups.Single().Path == "[CC]" && reread.Entries.Any(e => e.Name == "[CC] Бухгалтерия" && e.Group == "[CC]") && reread.Entries.Any(e => e.Name == "[NBS] ЗУП ") && exportedRead.Entries.Count == 2 && CatalogReconciler.Prepare(bracketCatalog, exported, allowSourceWrite: true).Rows.Count == 0 && newlineRejected, "Names and groups with square brackets and trailing spaces import, save to official list and export cleanly while newlines remain rejected");
        string commonDir = Path.Combine(root, "common-additional"); Directory.CreateDirectory(commonDir);
        string commonPersonal = Path.Combine(commonDir, "ibases.v8i"), commonList = Path.Combine(commonDir, "Default.v8i");
        string localCfg = Path.Combine(commonDir, "1cestart.cfg"), sharedCfg = Path.Combine(commonDir, "1cescmn.cfg");
        File.WriteAllText(commonList, "[SharedGroup]\nID=sg-1\nFolder=/\nOrderInTree=256\nExternal=1\n[[CC] SharedBase]\nID=sb-1\nConnect=Srvr=\"10.10.11.4\";Ref=\"prod_cc\";\nFolder=/SharedGroup\nOrderInTree=512\nExternal=1\nVersion=8.3\n", new UTF8Encoding(true));
        File.WriteAllText(commonPersonal, "[MyOwn]\nID=own-1\nConnect=File=\"D:\\Own\";\nFolder=/\nOrderInTree=100\nVersion=8.3\n", new UTF8Encoding(true));
        byte[] untouchedPersonal = File.ReadAllBytes(commonPersonal);
        var addSession = OfficialListSession.Load(commonPersonal, Array.Empty<string>(), new[] { new ListSource { Path = commonList, Platform = "8.2", Enabled = true } });
        var addStore = new CatalogStore(Path.Combine(commonDir, "data"));
        var addCat = addSession.Refresh(new()); addStore.Save(addCat);
        check(File.ReadAllBytes(commonPersonal).SequenceEqual(untouchedPersonal) && addSession.IsCommon("sb-1") && addSession.PersonalDuplicates == 0 && addCat.Bases.Single(b => b.Id == "sb-1").Version == "8.2" && !addCat.Bases.Single(b => b.Id == "sb-1").ListSources.Contains(commonPersonal, StringComparer.OrdinalIgnoreCase), "Additional common list loads with version override without copying entries into user ibases.v8i");
        // CommonCfgLocation indirection through 1cescmn.cfg discovers CommonInfoBases automatically.
        File.WriteAllText(sharedCfg, "CommonInfoBases=\"" + commonList + "\"\n");
        File.WriteAllText(localCfg, "CommonCfgLocation=\"" + sharedCfg + "\"\n");
        var cfgSession = OfficialListSession.Load(commonPersonal, new[] { localCfg });
        check(cfgSession.IsCommon("sb-1") && cfgSession.Sources.Contains(commonList, StringComparer.OrdinalIgnoreCase), "CommonCfgLocation discovers CommonInfoBases from shared 1cescmn.cfg");
        // Existing non-External duplicates in user ibases.v8i are detected and cleaned safely.
        File.AppendAllText(commonPersonal, "\n[SharedGroup]\nID=sg-1\nFolder=/\nOrderInTree=256\n\n[[CC] SharedBase]\nID=sb-1\nConnect=Srvr=\"10.10.11.4\";Ref=\"prod_cc\";\nFolder=/MyCustom\nOrderInTree=512\nVersion=8.3\n", new UTF8Encoding(false));
        var dupSession = OfficialListSession.Load(commonPersonal, new[] { localCfg });
        var dupCat = dupSession.Refresh(addCat);
        check(dupSession.PersonalDuplicates == 2, "Non-External copies of common records in ibases.v8i are detected as duplicates");
        var cleaned = dupSession.CleanPersonalDuplicates(dupCat, addStore);
        var afterClean = V8iImporter.Read(commonPersonal);
        check(cleaned.Removed == 1 && cleaned.MarkedExternal == 1 && dupSession.PersonalDuplicates == 0 && afterClean.Groups.Count == 0 && afterClean.Entries.Any(e => e.Id == "own-1") && afterClean.Entries.Single(e => e.Id == "sb-1").V8iFields.GetValueOrDefault("External") == "1" && afterClean.Entries.Single(e => e.Id == "sb-1").Group == "MyCustom", "Duplicate cleanup removes unchanged copies and marks moved entries External=1 while preserving personal bases");
        // def.usr last-user lookup & default global credentials fallback.
        string profileRoot = Path.Combine(root, "profile-defusr");
        var probeBase = new BaseEntry { Id = Guid.NewGuid().ToString(), Name = "DefUsrBase", Kind = "Server", Location = "srv/db", Version = "8.3" };
        string baseProfile = Path.Combine(profileRoot, "1C", "1cv8", probeBase.Id);
        Directory.CreateDirectory(baseProfile);
        File.WriteAllText(Path.Combine(baseProfile, "def.usr"), "{\"Иванов \"\"Иван\"\"\"}", new UTF8Encoding(true));
        File.WriteAllText(Path.Combine(baseProfile, "lognhist.reg"), "{1,0,\"\",\"\",0,1,\r\n{0,2,\r\n{\"Администратор\"},\r\n{\"Бухгалтер\"}\r\n},\"\",0,\r\n{}\r\n}", new UTF8Encoding(true));
        var lastUsers = BaseProfileDirectories.ReadLastUsers(probeBase, profileRoot);
        check(BaseProfileDirectories.ReadLastUser(probeBase, profileRoot) == "Администратор" && lastUsers.SequenceEqual(new[] { "Администратор", "Бухгалтер", "Иванов \"Иван\"" }) && BaseProfileDirectories.ParseDefUsr("{\"Петров\"}") == "Петров" && BaseProfileDirectories.ParseDefUsr("{}") == null, "lognhist.reg and def.usr parse recent 1C usernames with lognhist.reg taking priority");
        var defPrefs = new Preferences { DefaultUserName = "GlobalAdmin", DefaultUserSecret = SecretStore.Protect("global-pass") };
        var fallbackBase = LaunchService.ApplyDefaultCredentials(new BaseEntry { Name = "Fallback", Kind = "Server", Location = "srv/db", Version = "8.3" }, defPrefs);
        var overrideBase = LaunchService.ApplyDefaultCredentials(new BaseEntry { Name = "Override", Kind = "Server", Location = "srv/db", Version = "8.3", UserName = "LocalUser", EnterpriseSecret = "", DesignerLogin = false }, defPrefs);
        var entPlan = LaunchService.Build(fallbackBase, false, "Авто", Array.Empty<PlatformInfo>(), requireInstalled: false);
        var desPlan = LaunchService.Build(fallbackBase, true, "Авто", Array.Empty<PlatformInfo>(), requireInstalled: false);
        var ovEntPlan = LaunchService.Build(overrideBase, false, "Авто", Array.Empty<PlatformInfo>(), requireInstalled: false);
        var ovDesPlan = LaunchService.Build(overrideBase, true, "Авто", Array.Empty<PlatformInfo>(), requireInstalled: false);
        check(entPlan.ArgumentList.Contains("GlobalAdmin") && entPlan.ArgumentList.Contains("global-pass") && desPlan.ArgumentList.Contains("GlobalAdmin") && desPlan.ArgumentList.Contains("global-pass") && ovEntPlan.ArgumentList.Contains("LocalUser") && !ovEntPlan.ArgumentList.Contains("global-pass") && !ovDesPlan.ArgumentList.Contains("GlobalAdmin"), "Global default credentials apply when base login is empty, preserve per-base user, and respect disabled login");
    }
}

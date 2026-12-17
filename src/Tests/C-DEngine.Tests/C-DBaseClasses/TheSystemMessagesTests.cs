// SPDX-FileCopyrightText: Copyright (c) 2009-2024 TRUMPF Laser GmbH, authors: C-Labs
//
// SPDX-License-Identifier: MPL-2.0

﻿using C_DEngine.Tests.TestCommon;
using nsCDEngine.BaseClasses;
using nsCDEngine.Communication;
using nsCDEngine.Engines;
using nsCDEngine.Engines.ThingService;
using nsCDEngine.Security;
using nsCDEngine.ViewModels;
using NUnit.Framework;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace CDEngine.BaseClasses.Net45.Tests
{
    [TestFixture]
    class TheSystemMessagesTests : TestHost
    {
        // Tests the eEngineEvents.IncomingMessage
        [Test]
        public void IncomingMessageEventTest()
        {
            var contentServiceThing = TheThingRegistry.GetBaseEngineAsThing(eEngineName.ContentService);
            var contentServiceEng = contentServiceThing.GetBaseEngine();
            int numberOfMessages = 0;
            string txt = "TEST_TXT";
            string payload = "TestPayload";
            TSM testMsg = new TSM(eEngineName.ContentService, txt, payload);
            contentServiceEng?.RegisterEvent(eEngineEvents.IncomingMessage, (t, o) =>
            {
                numberOfMessages++;
                if (o is TheProcessMessage msg)
                {
                    Assert.That(txt, Is.EqualTo(msg.Message.TXT));
                    Assert.That(payload, Is.EqualTo(msg.Message.PLS));
                    Assert.That(contentServiceEng.GetEngineName(), Is.EqualTo(msg.Message.ENG));
                    testMsg.PLS = "TestPayload2";
                    //Assert.AreNotEqual(msg.Message.PLS, testMsg.PLS); // This fails
                }
                if (t is ICDEThing thing)
                {
                    Assert.That(contentServiceThing.cdeMID, Is.EqualTo(thing.GetBaseThing().cdeMID));
                }
            });
            TheCommCore.PublishCentral(testMsg, true);
            TheCommonUtils.SleepOneEye(5000, 1000);
            Assert.That(numberOfMessages, Is.EqualTo(1));
        }

        // Tests the eEngineEvents.IncomingMessage2 - fired for both Thing and Engine messages
        [Test]
        public void IncomingMessage2EventTest()
        {
            var contentServiceThing = TheThingRegistry.GetBaseEngineAsThing(eEngineName.ContentService);
            var contentServiceEng = contentServiceThing.GetBaseEngine();
            int numberOfMessages = 0;
            string txt = "CDE_GET_SERVICEINFO";
            string payload = "CHNL";
            TSM testMsg = new TSM(eEngineName.ContentService, txt, payload);
            contentServiceThing?.RegisterEvent(eEngineEvents.IncomingEngineMessage, (t, o) =>
            {
                // Two messages should be received here - The first intercepts the CDE_GET_SERVICEINFO
                // The second intercepts the CDE_SERVICEINFO response (since originator Thing was set to ContentService)
                numberOfMessages++;
            });
            testMsg.SetOriginatorThing(contentServiceThing);
            TheCommCore.PublishCentral(testMsg, true);
            TheCommonUtils.SleepOneEye(5000, 1000);
            Assert.That(numberOfMessages, Is.EqualTo(2));
        }

        [Test]
        public void ABlobRequest_ReadsFilesInClientBinOnly()
        {
            var outside = Path.Combine(TheBaseAssets.MyServiceHostInfo.ClientBinRootDirectory, "cdeoutside.txt");
            var inside = Path.Combine(ClientBin, "cdeinside.txt");
            Directory.CreateDirectory(ClientBin);
            File.WriteAllText(outside, "outside");
            File.WriteAllText(inside, "inside");
            try
            {
                foreach (var name in NamesOutsideClientBin(outside))
                {
                    Assert.That(TheCDEngines.MyContentEngine.GetBlob(name, null, false)?.BlobData, Is.Null, name);
                    Assert.That(TheCommonUtils.GetSystemResource(null, name), Is.Null, name);
                }
                Assert.That(TheCDEngines.MyContentEngine.GetBlob("cdeinside.txt", null, false)?.BlobData, Is.EqualTo(Encoding.UTF8.GetBytes("inside")));
            }
            finally
            {
                File.Delete(outside);
                File.Delete(inside);
            }
        }

        [Test]
        public void AFilePush_WritesFilesInClientBinOnly()
        {
            var root = TheBaseAssets.MyServiceHostInfo.ClientBinRootDirectory;
            var inside = Path.Combine(ClientBin, "cdepushed.txt");
            try
            {
                foreach (var name in NamesOutsideClientBin(Path.Combine(root, "cdeoutside.txt")))
                    Assert.That(TheCommonUtils.SaveBlobToDisk(new TSM(eEngineName.ContentService, "", "pushed"), new[] { "CDE_FILEPUSH", name }, null), Is.Null, name);
                Assert.That(Directory.GetFiles(root, "cdeoutside*"), Is.Empty);

                TheCommonUtils.SaveBlobToDisk(new TSM(eEngineName.ContentService, "", "pushed"), new[] { "CDE_FILEPUSH", "cdepushed.txt" }, null);
                Assert.That(File.ReadAllText(inside), Is.EqualTo("pushed"));
            }
            finally
            {
                foreach (var file in Directory.GetFiles(root, "cdeoutside*"))
                    File.Delete(file);
                File.Delete(inside);
            }
        }

        [Test]
        public void ACloudNode_IgnoresFilePushAndProvisioning()
        {
            var contentService = TheCDEngines.MyContentEngine;
            var pushed = Path.Combine(ClientBin, "cdecloudpush.txt");
            var provisioning = TheBaseAssets.MyCrypto.EncryptKV(new Dictionary<string, string> { ["cdeTestProvisioned"] = "true" });
            WithScope(() =>
            {
                try
                {
                    TheBaseAssets.MyServiceHostInfo.AllowRemoteAdministration = true;
                    // The second pass is the control: a node that is no cloud node writes the file
                    foreach (var isCloudService in new[] { true, false })
                    {
                        TheBaseAssets.MyServiceHostInfo.IsCloudService = isCloudService;
                        contentService.GetBaseEngine().ProcessMessage(new TSM(eEngineName.ContentService, "CDE_FILEPUSH:cdecloudpush.txt", "pushed"));
                        Assert.That(File.Exists(pushed), Is.EqualTo(!isCloudService));
                    }

                    TheBaseAssets.MyServiceHostInfo.IsCloudService = true;
                    contentService.HandleMessage(null, new TheProcessMessage { Message = new TSM(eEngineName.ContentService, "CDE_PROVISION_NODE") { PLB = provisioning } });
                    Assert.That(TheBaseAssets.MySettings.GetSetting("cdeTestProvisioned"), Is.Null.Or.Empty);
                }
                finally
                {
                    TheBaseAssets.MyServiceHostInfo.IsCloudService = false;
                    TheBaseAssets.MyServiceHostInfo.AllowRemoteAdministration = false;
                    File.Delete(pushed);
                }
            });
        }

        [Test]
        public void ANode_TakesProvisioningAndFilesOnlyWithRemoteAdministration()
        {
            var hostInfo = TheBaseAssets.MyServiceHostInfo;
            var requiresConfiguration = hostInfo.RequiresConfiguration;
            var engine = TheCDEngines.MyContentEngine.GetBaseEngine();
            var pushed = new[] { Path.Combine(ClientBin, "cdenodepush.txt"), Path.Combine(ClientBin, "updates", "cdenodeupdate.txt") };
            var hadUpdates = Directory.Exists(Path.Combine(ClientBin, "updates"));
            try
            {
                // The second pass is the control
                foreach (var allowed in new[] { false, true })
                {
                    hostInfo.AllowRemoteAdministration = allowed;
                    Provision("node", allowed);
                    engine.ProcessMessage(new TSM(eEngineName.ContentService, "CDE_FILEPUSH:cdenodepush.txt", "pushed"));
                    engine.ProcessMessage(new TSM(eEngineName.ContentService, "CDE_UPDPUSH:updates/cdenodeupdate.txt", "pushed"));

                    Assert.That(TheBaseAssets.MySettings.GetSetting("cdeTestProvisionedNode"), allowed ? Is.EqualTo("node") : Is.Null.Or.Empty);
                    Assert.That(pushed.Select(File.Exists), Is.All.EqualTo(allowed));
                }
            }
            finally
            {
                // Provisioning is also the way to take back what it left in the settings of the host
                hostInfo.AllowRemoteAdministration = true;
                Provision("", false);
                hostInfo.AllowRemoteAdministration = false;
                hostInfo.RequiresConfiguration = requiresConfiguration;
                foreach (var file in pushed.Where(File.Exists))
                    File.Delete(file);
                if (!hadUpdates && Directory.Exists(Path.Combine(ClientBin, "updates")))
                    Directory.Delete(Path.Combine(ClientBin, "updates"), true);
            }
        }

        private static void Provision(string value, bool allowRemoteAdministration)
        {
            var settings = new Dictionary<string, string> { ["cdeTestProvisionedNode"] = value, ["AllowRemoteAdministration"] = allowRemoteAdministration.ToString() };
            TheCDEngines.MyContentEngine.HandleMessage(null, new TheProcessMessage { Message = new TSM(eEngineName.ContentService, "CDE_PROVISION_NODE") { PLB = TheBaseAssets.MyCrypto.EncryptKV(settings) } });
        }

        [Test]
        public void AFileName_NeverReachesTheFoldersOfTheEngine()
        {
            var closed = new[] { "cache", "__cachetorestore", "__cacheold", "backups", "config" };
            var readOnly = new[] { "scripts", "updates" };
            // Other names a file system opens the same folders for: Windows by a suffix or a short name, a file system that ignores case by a character it reads as letters,
            // and a file system that ignores a format character such as U+200C by the name without it
            var alike = new[] { "Backups.", "backups::$INDEX_ALLOCATION", "__CACH~1", "backup\u017F", "con\uFB01g", "conf\u0131g", "bac\u212Aups", "ba\u200Dckups", "_\u200C_cacheold", "_\u200C_cachetorestore", "__cache\u200Bold" };
            var folders = closed.Concat(readOnly).ToArray();
            var existing = folders.Where(folder => Directory.Exists(Path.Combine(ClientBin, folder))).ToList();
            try
            {
                foreach (var folder in folders.Concat(alike))
                    foreach (var name in new[] { $"{folder}/cdetest.txt", $"cdetest/../{folder}/cdetest.txt" })
                        Assert.That(TheCommonUtils.SaveBlobToDisk(new TSM(eEngineName.ContentService, "", "pushed"), new[] { "", name }, null), Is.Null, name);

                foreach (var folder in folders)
                {
                    Assert.That(File.Exists(Path.Combine(ClientBin, folder, "cdetest.txt")), Is.False, folder);
                    Directory.CreateDirectory(Path.Combine(ClientBin, folder));
                    File.WriteAllText(Path.Combine(ClientBin, folder, "cdetest.txt"), "kept");
                }
                foreach (var folder in folders.Concat(alike))
                    foreach (var name in new[] { $"{folder}/cdetest.txt", $"cdetest/../{folder}/cdetest.txt" })
                        if (!readOnly.Contains(folder))
                        {
                            Assert.That(TheCDEngines.MyContentEngine.GetBlob(name, null, false)?.BlobData, Is.Null, name);
                            Assert.That(TheCommonUtils.GetSystemResource(null, name), Is.Null, name);
                        }
                        else
                            Assert.That(TheCommonUtils.GetSystemResource(null, name), Is.Not.Null, name);
            }
            finally
            {
                foreach (var folder in folders.Where(folder => Directory.Exists(Path.Combine(ClientBin, folder))))
                {
                    if (existing.Contains(folder))
                        File.Delete(Path.Combine(ClientBin, folder, "cdetest.txt"));
                    else
                        Directory.Delete(Path.Combine(ClientBin, folder), true);
                }
            }
        }

        [Test]
        public void AShortName_NeverReachesTheFoldersOfTheEngine()
        {
            if (!OperatingSystem.IsWindows())
                Assert.Ignore("Only Windows opens a folder by its short name");
            var hostInfo = TheBaseAssets.MyServiceHostInfo;
            var root = hostInfo.ClientBinRootDirectory;
            // The folder of the test host may be on a volume without short names, the temp folder mostly is not
            var tempRoot = Path.Combine(Path.GetTempPath(), "cdeshortnames" + Guid.NewGuid().ToString("N").Substring(0, 8)) + Path.DirectorySeparatorChar;
            var clientBin = Path.Combine(tempRoot, "ClientBin");
            try
            {
                // Four entries take the short names __CACH~1 to __CACH~4, so Windows gives __cacheold a short name made from a hash
                foreach (var i in Enumerable.Range(1, 4))
                    Directory.CreateDirectory(Path.Combine(clientBin, $"__cachefill{i}"));
                foreach (var folder in new[] { "__cacheold", "cdelongfoldername" })
                {
                    Directory.CreateDirectory(Path.Combine(clientBin, folder));
                    File.WriteAllText(Path.Combine(clientBin, folder, "cdetest.txt"), "kept");
                }
                var oldCache = ShortName(Path.Combine(clientBin, "__cacheold"));
                Assume.That(oldCache, Is.Not.EqualTo("__cacheold"), "The volume of the temp folder has no short names");
                Assume.That(oldCache, Does.Not.StartWith("__CACH"));

                hostInfo.ClientBinRootDirectory = tempRoot;
                var name = $"{oldCache}/cdetest.txt";
                Assert.That(TheCommonUtils.GetSystemResource(null, name), Is.Null, name);
                Assert.That(TheCDEngines.MyContentEngine.GetBlob(name, null, false)?.BlobData, Is.Null, name);
                Assert.That(TheCommonUtils.SaveBlobToDisk(new TSM(eEngineName.ContentService, "", "pushed"), new[] { "", name }, null), Is.Null, name);
                Assert.That(File.ReadAllText(Path.Combine(clientBin, "__cacheold", "cdetest.txt")), Is.EqualTo("kept"));
                // The control: Path.GetFullPath replaces a short name with the long name, so the short name of another folder is read
                var longFolder = $"{ShortName(Path.Combine(clientBin, "cdelongfoldername"))}/cdetest.txt";
                Assert.That(TheCommonUtils.GetSystemResource(null, longFolder), Is.Not.Null, longFolder);
            }
            finally
            {
                hostInfo.ClientBinRootDirectory = root;
                Directory.Delete(tempRoot, true);
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetShortPathName(string lpszLongPath, StringBuilder lpszShortPath, uint cchBuffer);

        private static string ShortName(string path)
        {
            var buffer = new StringBuilder(1024);
            return Path.GetFileName(GetShortPathName(path, buffer, (uint)buffer.Capacity) == 0 ? path : buffer.ToString());
        }

        [Test]
        public void AFolderNameOutsideOfAscii_IsNoFolderOfTheEngine()
        {
            // A file system reads these names as their own letters only
            var folders = new[] { "Документы", "图片", "Übersicht" };
            try
            {
                foreach (var folder in folders)
                {
                    var name = $"{folder}/cdetest.txt";
                    Assert.That(TheCommonUtils.SaveBlobToDisk(new TSM(eEngineName.ContentService, "", "pushed"), new[] { "", name }, null), Is.Not.Null, name);
                    Assert.That(File.ReadAllText(Path.Combine(ClientBin, folder, "cdetest.txt")), Is.EqualTo("pushed"), name);
                    Assert.That(TheCommonUtils.GetSystemResource(null, name), Is.Not.Null, name);
                }
            }
            finally
            {
                foreach (var folder in folders.Select(folder => Path.Combine(ClientBin, folder)).Where(Directory.Exists))
                    Directory.Delete(folder, true);
            }
        }

        [Test]
        public void OpenFile_ChangesNeitherScriptsNorUpdates()
        {
            var folders = new[] { "scripts", "updates" };
            var existing = folders.Where(folder => Directory.Exists(Path.Combine(ClientBin, folder))).ToList();
            try
            {
                foreach (var folder in folders)
                {
                    Directory.CreateDirectory(Path.Combine(ClientBin, folder));
                    File.WriteAllText(Path.Combine(ClientBin, folder, "cdetest.txt"), "kept");
                    foreach (var name in new[] { $"{folder}/cdetest.txt", $"cdetest/../{folder}/cdetest.txt" })
                    {
                        foreach (var (mode, access) in new[] { (FileMode.Truncate, FileAccess.Write), (FileMode.Open, FileAccess.ReadWrite), (FileMode.Append, FileAccess.Write), (FileMode.Create, FileAccess.Write), (FileMode.OpenOrCreate, FileAccess.Write) })
                            using (var stream = TheCommonUtils.cdeOpenFile(name, mode, access))
                                Assert.That(stream, Is.Null, $"{name} {mode} {access}");
                        // The control: reading is allowed
                        using (var stream = TheCommonUtils.cdeOpenFile(name, FileMode.Open, FileAccess.Read))
                            Assert.That(stream, Is.Not.Null, name);
                    }
                    Assert.That(File.ReadAllText(Path.Combine(ClientBin, folder, "cdetest.txt")), Is.EqualTo("kept"), folder);
                }
            }
            finally
            {
                foreach (var folder in folders.Where(folder => Directory.Exists(Path.Combine(ClientBin, folder))))
                {
                    if (existing.Contains(folder))
                        File.Delete(Path.Combine(ClientBin, folder, "cdetest.txt"));
                    else
                        Directory.Delete(Path.Combine(ClientBin, folder), true);
                }
            }
        }

        [Test]
        public void APluginSave_NeverWritesUpdates()
        {
            var updates = Path.Combine(ClientBin, "updates");
            var hadUpdates = Directory.Exists(updates);
            try
            {
                // The content engine saves to ClientBin, the NMI engine to a folder of its own in ClientBin
                var names = new Dictionary<IBaseEngine, string[]>
                {
                    [TheCDEngines.MyContentEngine.GetBaseEngine()] = new[] { "updates/cdetest.txt", "cdetest/../updates/cdetest.txt" },
                    [TheCDEngines.MyNMIService.GetBaseEngine()] = new[] { "../updates/cdetest.txt", "../cdetest/../updates/cdetest.txt" },
                };
                foreach (var (engine, engineNames) in names)
                    foreach (var name in engineNames)
                        Assert.That(TheCommonUtils.SaveBlobToDisk(engine, new TSM(eEngineName.ContentService, "", "pushed"), new[] { "", name }), Is.Null, $"{engine.GetEngineName()} {name}");
                Assert.That(Directory.Exists(updates) ? Directory.GetFiles(updates, "cdetest*") : Array.Empty<string>(), Is.Empty);
            }
            finally
            {
                if (Directory.Exists(updates))
                {
                    if (hadUpdates)
                        foreach (var file in Directory.GetFiles(updates, "cdetest*"))
                            File.Delete(file);
                    else
                        Directory.Delete(updates, true);
                }
            }
        }

        [Test]
        public void ARefusedFilePush_FiresNoFileReceived()
        {
            var engine = TheCDEngines.MyContentEngine.GetBaseEngine();
            var received = new ConcurrentQueue<string>();
            Action<ICDEThing, object> onFileReceived = (sender, message) => received.Enqueue((message as TheProcessMessage)?.Message?.TXT ?? "(null)");
            var pushed = Path.Combine(ClientBin, "cdereceived.txt");
            engine.RegisterEvent(eEngineEvents.FileReceived, onFileReceived);
            try
            {
                TheBaseAssets.MyServiceHostInfo.AllowRemoteAdministration = true;
                engine.ProcessMessage(new TSM(eEngineName.ContentService, "CDE_FILEPUSH:config/cdereceived.txt", "pushed"));
                // The control: the push that was taken after the one that was refused. The event is fired on the thread pool,
                // which takes seconds on a build agent with few cores
                engine.ProcessMessage(new TSM(eEngineName.ContentService, "CDE_FILEPUSH:cdereceived.txt", "pushed"));
                Assert.That(() => received.Contains("cdereceived.txt"), Is.True.After(30000, 50));
                TheCommonUtils.SleepOneEye(500, 100);
                Assert.That(received, Is.EqualTo(new[] { "cdereceived.txt" }));
                Assert.That(File.Exists(Path.Combine(ClientBin, "config", "cdereceived.txt")), Is.False);
            }
            finally
            {
                engine.UnregisterEvent(eEngineEvents.FileReceived, onFileReceived);
                TheBaseAssets.MyServiceHostInfo.AllowRemoteAdministration = false;
                File.Delete(pushed);
            }
        }

        [Test]
        public void AScopeViolation_IsLoggedWithoutTheScope()
        {
            var foreignScope = TheBaseAssets.MyScopeManager.GetScrambledScopeIDFromEasyID(TheScopeManager.GenerateNewScopeID());
            var message = new TheProcessMessage { Topic = $"{eEngineName.ContentService}@{foreignScope}", Message = new TSM(eEngineName.ContentService, "CDE_PING") };

            WithScope(() => TheCDEngines.MyContentEngine.GetBaseEngine().ProcessMessage(message));

            // The log is written asynchronously
            Assert.That(ScopeViolationsInLog, Is.Not.Empty.After(5000, 50));
            Assert.That(ScopeViolationsInLog(), Has.None.Contain("@"));
        }

        private static List<string> ScopeViolationsInLog()
        {
            return TheBaseAssets.MySYSLOG.MyMessageLog.MyMirrorCache.MyRecords.Values
                .Select(entry => entry.Message?.TXT)
                .Where(text => text?.StartsWith("Scope Violation") == true)
                .ToList();
        }

        // The test host runs without a scope. Gives it one for the action, without the scope event that restarts the routes of the host
        private static void WithScope(Action action)
        {
            var scopeManager = (TheDefaultScopeManager)TheBaseAssets.MyScopeManager;
            var (scopeId, isScopingEnabled) = (scopeManager.ScopeID, scopeManager.IsScopingEnabled);
            scopeManager.ScopeID = scopeManager.GetRealScopeIDFromEasyID(TheScopeManager.GenerateNewScopeID());
            scopeManager.IsScopingEnabled = true;
            try
            {
                action();
            }
            finally
            {
                scopeManager.ScopeID = scopeId;
                scopeManager.IsScopingEnabled = isScopingEnabled;
            }
        }

        private static string ClientBin => Path.Combine(TheBaseAssets.MyServiceHostInfo.ClientBinRootDirectory, "ClientBin");

        // Names that leave ClientBin: relative, in front of a ';' suffix, and rooted
        private static string[] NamesOutsideClientBin(string outsideFile)
        {
            var rooted = "/" + outsideFile.Substring(Path.GetPathRoot(outsideFile).Length - 1);
            return new[] { "../cdeoutside.txt", "../cdeoutside.txt;x.png", rooted };
        }

        [SetUp]
        public void InitTests()
        {
            StartHost();
        }

        [TearDown]
        public void ShutdownHost()
        {
            StopHost();
        }
    }
}

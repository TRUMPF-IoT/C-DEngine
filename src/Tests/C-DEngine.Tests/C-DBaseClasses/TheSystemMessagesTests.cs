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
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
            // Other names a file system opens the same folders for: Windows by a suffix or a short name, a file system that ignores case by a character it reads as letters
            var alike = new[] { "Backups.", "backups::$INDEX_ALLOCATION", "__CACH~1", "backup\u017F", "con\uFB01g" };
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

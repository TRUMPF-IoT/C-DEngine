// SPDX-FileCopyrightText: Copyright (c) 2009-2026 TRUMPF Laser GmbH, authors: C-Labs
//
// SPDX-License-Identifier: MPL-2.0

using C_DEngine.Tests.TestCommon;
using NUnit.Framework;
using nsCDEngine.BaseClasses;
using nsCDEngine.Communication;
using nsCDEngine.Security;
using nsCDEngine.ViewModels;
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace CDEngine.Communication.Net45.Tests
{
    [TestFixture]
    public class TheCommCoreTests : TestHost
    {
        private const string Secret = "SECRET-PAYLOAD-123";

        private readonly List<Action> undo = new List<Action>();
        private string nodeScope;

        [SetUp]
        public void InitTests()
        {
            StartHost();
            // A node without a scope refuses every ISB request before it looks at it, and the test host
            // loses the scope it sets before the application starts.
            var scopeManager = (TheDefaultScopeManager)TheBaseAssets.MyScopeManager;
            nodeScope = TheScopeManager.GenerateNewScopeID();
            Change(() => scopeManager.ScopeID, v => scopeManager.ScopeID = v, scopeManager.GetRealScopeIDFromEasyID(nodeScope));
            Change(() => scopeManager.IsScopingEnabled, v => scopeManager.IsScopingEnabled = v, true);
        }

        [TearDown]
        public void ShutdownHost()
        {
            for (var i = undo.Count - 1; i >= 0; i--)
                undo[i]();
            undo.Clear();
            StopHost();
        }

        private void Change<T>(Func<T> get, Action<T> set, T value)
        {
            var previous = get();
            undo.Add(() => set(previous));
            set(value);
        }

        private void RunAsCloudService(bool isCloudService)
        {
            var host = TheBaseAssets.MyServiceHostInfo;
            Change(() => host.IsCloudService, v => host.IsCloudService = v, isCloudService);
        }

        [Test]
        public void ARejectedRequest_KeepsTheConnectionOfTheNodeItClaimsToComeFrom()
        {
            var nodeId = Guid.NewGuid();
            var sender = StartIncomingSender(nodeId, null);

            // No session and no valid ISB path: the request proves nothing, it only names the node in its header.
            var request = CreateRequest("/ISB", nodeId);
            TheCommCore.MyHttpService.cdeProcessPost(request);

            Assert.That(request.ErrorDescription, Does.StartWith("1702:"));
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(nodeId), Is.SameAs(sender));
        }

        [Test]
        public void ARejectedRequest_EndsTheConnectionOfItsOwnSession()
        {
            var nodeId = Guid.NewGuid();
            var session = TheBaseAssets.MySession.CreateSession(new TheRequestData { DeviceID = nodeId }, Guid.Empty);
            session.MyDevice = nodeId;
            TheBaseAssets.MySession.WriteSession(session);
            StartIncomingSender(nodeId, session);

            // A telegram that starts with a null byte is refused with 1709 once the session is known.
            var isbPath = TheBaseAssets.MyScopeManager.GetISBPath("/", cdeSenderType.CDE_BACKCHANNEL, cdeSenderType.CDE_BACKCHANNEL, 2, session.cdeMID, false);
            var request = CreateRequest(isbPath, nodeId);
            request.PostData = new byte[] { 0, 1, 2 };
            request.PostDataLength = request.PostData.Length;
            TheCommCore.MyHttpService.cdeProcessPost(request);

            Assert.That(request.ErrorDescription, Does.StartWith("1709:"));
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(nodeId), Is.Null);
        }

        [Test]
        public void APickUpWithTheSessionOfTheNode_GetsItsMessages()
        {
            var (sender, session) = ConnectNode(Guid.NewGuid());
            QueueSecretFor(sender);

            Assert.That(PickUp(session), Does.Contain(Secret));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AnOrphanNamedByAnotherNode_IsDroppedFromTheQueuesOnlyOutsideTheCloud(bool onCloudService)
        {
            RunAsCloudService(onCloudService);
            var (sender, session) = ConnectNode(Guid.NewGuid());
            QueueSecretFor(sender);

            // The queued message comes from this node, and the request of the other node names this node as the orphan
            var request = new TSM(eEngineName.ContentService, "CDE_DELETEORPHAN", TheBaseAssets.MyServiceHostInfo.MyDeviceInfo.DeviceID.ToString());
            var handled = TheCorePubSub.ParseSimplex("CDE_SYSTEMWIDE", request, sender);

            // A cloud node neither drops the messages nor passes the request on
            Assert.That(handled, Is.EqualTo(onCloudService));
            Assert.That(PickUp(session), onCloudService ? Does.Contain(Secret) : Does.Not.Contain(Secret));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ACloudNodeWithoutNMI_DoesNotAskItsNodesForTheirUsers(bool disableNMI)
        {
            RunAsCloudService(true);
            var host = TheBaseAssets.MyServiceHostInfo;
            Change(() => host.IsUsingUserMapper, v => host.IsUsingUserMapper = v, true);
            Change(() => host.DisableNMI, v => host.DisableNMI = v, disableNMI);
            var nodeId = Guid.NewGuid();
            var (_, session) = ConnectNode(nodeId);

            TheQueuedSenderRegistry.UserCheck(0);
            // A message on the same way to the node marks the end of what the check sent
            var scrambledScopeId = TheBaseAssets.MyScopeManager.GetScrambledScopeID(TheBaseAssets.MyScopeManager.ScopeID, true);
            TheCommCore.PublishToNode(nodeId, scrambledScopeId, new TSM(eEngineName.ContentService, "CDE_TEST_MARKER"));

            var pickedUp = new StringBuilder();
            Assert.That(() => pickedUp.Append(PickUp(session)).ToString(), Does.Contain("CDE_TEST_MARKER").After(5000, 100));
            Assert.That(pickedUp.ToString(), disableNMI ? Does.Not.Contain("CDE_INIT_SYNC") : Does.Contain("CDE_INIT_SYNC"));
        }

        [Test]
        public void ARequestWithAnUnknownSession_GetsNeitherTheSessionNorTheMessagesOfTheNodeItNames()
        {
            var nodeId = Guid.NewGuid();
            var (sender, session) = ConnectNode(nodeId);
            QueueSecretFor(sender);

            var isbPath = TheBaseAssets.MyScopeManager.GetISBPath("/", cdeSenderType.CDE_BACKCHANNEL, cdeSenderType.CDE_BACKCHANNEL, 2, Guid.NewGuid(), false);
            var request = CreateRequest(isbPath, nodeId);
            SetBody(request, "[{\"TOP\":\"CDE_PICKUP\"}]");
            TheCommCore.MyHttpService.cdeProcessPost(request);

            Assert.That(ResponseText(request), Does.Not.Contain(Secret));
            AssertStillConnected(nodeId, sender, session);
            Assert.That(request.ErrorDescription, Does.StartWith("1703:"));
        }

        [Test]
        public void ARequestOutsideTheIsb_GetsNoSessionOfTheNodeItNames()
        {
            var nodeId = Guid.NewGuid();
            var (sender, session) = ConnectNode(nodeId);

            var request = CreateRequest("/NoSuchPage.html", nodeId);
            TheCommCore.MyHttpService.cdeProcessPost(request);

            Assert.That(request.SessionState, Is.Not.SameAs(session));
            AssertStillConnected(nodeId, sender, session);
        }

        [Test]
        public void ASessionFromOutsideTheIsb_GetsNeitherTheSessionNorTheMessagesOfTheNodeItNames()
        {
            var nodeId = Guid.NewGuid();
            var (sender, session) = ConnectNode(nodeId);
            QueueSecretFor(sender);
            var page = CreateRequest("/NoSuchPage.html", nodeId);
            TheCommCore.MyHttpService.cdeProcessPost(page);

            // The cookie of that page carries the same session as this ISB path
            var isbPath = TheBaseAssets.MyScopeManager.GetISBPath("/", cdeSenderType.CDE_BACKCHANNEL, cdeSenderType.CDE_BACKCHANNEL, 2, page.SessionState.cdeMID, false);
            var request = CreateRequest(isbPath, nodeId);
            SetBody(request, "[{\"TOP\":\"CDE_PICKUP\"}]");
            TheCommCore.MyHttpService.cdeProcessPost(request);

            Assert.That(ResponseText(request), Does.Not.Contain(Secret));
            AssertStillConnected(nodeId, sender, session);
            Assert.That(request.ErrorDescription, Does.StartWith("1713:"));
        }

        [Test]
        public void AConnectWithoutTelegram_KeepsTheConnectionOfTheNodeItNames([Values] bool onCloudService)
        {
            var nodeId = Guid.NewGuid();
            var (sender, session) = ConnectNode(nodeId);
            QueueSecretFor(sender);
            RunAsCloudService(onCloudService);

            var connect = CreateRequest(NewSessionPath(), nodeId);
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            AssertStillConnected(nodeId, sender, session);
            Assert.That(PickUp(connect), Does.Not.Contain(Secret));
            Assert.That(connect.ErrorDescription, Does.StartWith("1713:"));
        }

        [Test]
        public void AConnectWithAnotherScope_KeepsTheConnectionOfTheNodeItNames([Values] bool onCloudService, [Values] bool withHeader)
        {
            var nodeId = Guid.NewGuid();
            var (sender, session) = ConnectNode(nodeId);
            QueueSecretFor(sender);
            RunAsCloudService(onCloudService);
            var otherScope = TheScopeManager.GenerateNewScopeID();

            // Over a WebSocket the node is named only in the telegram, never in a header.
            var connect = CreateRequest(NewSessionPath(), withHeader ? nodeId : Guid.Empty);
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeIDFromEasyID(otherScope)));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            Assert.That(sender.MyTargetNodeChannel.HasRScope(TheBaseAssets.MyScopeManager.GetRealScopeIDFromEasyID(otherScope)), Is.False);
            AssertStillConnected(nodeId, sender, session);
            Assert.That(PickUp(connect), Does.Not.Contain(Secret));
            Assert.That(connect.ErrorDescription, Does.StartWith(onCloudService ? "1717:" : "1715:"));
        }

        [Test]
        public void AConnectWithTheScopeOfTheNode_TakesOverItsConnection([Values] bool onCloudService)
        {
            var nodeId = Guid.NewGuid();
            var (sender, session) = ConnectNode(nodeId);
            QueueSecretFor(sender);
            RunAsCloudService(onCloudService);

            var connect = CreateRequest(NewSessionPath(), nodeId);
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeID()));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            Assert.That(connect.ErrorDescription, Is.Null);
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(nodeId), Is.SameAs(sender));
            Assert.That(sender.MyTargetNodeChannel.MySessionState, Is.SameAs(connect.SessionState));
            Assert.That(session.HasExpired, Is.True);
            Assert.That(PickUp(connect), Does.Contain(Secret));
        }

        [Test]
        public void AConnectWithTheScopeOfTheNode_OverAWebSocketIsAccepted()
        {
            var nodeId = Guid.NewGuid();
            ConnectNode(nodeId);
            RunAsCloudService(true);

            var connect = CreateRequest(NewSessionPath(), Guid.Empty);
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeID()));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            Assert.That(connect.ErrorDescription, Is.Null);
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(nodeId), Is.Not.Null);
        }

        [TestCase(cdeSenderType.CDE_BACKCHANNEL, "1713:")]
        [TestCase(cdeSenderType.CDE_JAVAJASON, "1703:")]
        public void TheCookieOfARequestOutsideTheIsb_GetsNeitherTheSessionNorTheMessagesOfTheNodeItNames(cdeSenderType claimedSenderType, string expectedError)
        {
            var nodeId = Guid.NewGuid();
            var (sender, session) = ConnectNode(nodeId);
            QueueSecretFor(sender);
            var page = CreateRequest("/NoSuchPage.html", nodeId);
            TheCommCore.MyHttpService.cdeProcessPost(page);
            var cookie = SessionCookieOf(page);

            var isbPath = TheBaseAssets.MyScopeManager.GetISBPath("/", claimedSenderType, cdeSenderType.CDE_BACKCHANNEL, 2, Guid.NewGuid(), false);
            var request = CreateRequest(isbPath, nodeId);
            request.Header["Cookie"] = cookie;
            SetBody(request, "[{\"TOP\":\"CDE_PICKUP\"}]");
            TheCommCore.MyHttpService.cdeProcessPost(request);

            Assert.That(ResponseText(request), Does.Not.Contain(Secret));
            AssertStillConnected(nodeId, sender, session);
            Assert.That(request.ErrorDescription, Does.StartWith(expectedError));
        }

        [Test]
        public void TheCookieOfARequestOutsideTheIsb_FindsItsSession()
        {
            var page = CreateRequest("/NoSuchPage.html", Guid.NewGuid());
            TheCommCore.MyHttpService.cdeProcessPost(page);

            var next = CreateRequest("/NoSuchPage.html", Guid.Empty);
            next.Header["Cookie"] = SessionCookieOf(page);
            TheCommCore.MyHttpService.cdeProcessPost(next);

            Assert.That(next.SessionState, Is.SameAs(page.SessionState));
            Assert.That(page.SessionState.MyDevice, Is.EqualTo(Guid.Empty));
        }

        [Test]
        public void ARequestWithTheSessionOfItsNode_IgnoresTheNodeItsHeaderNames()
        {
            var nodeId = Guid.NewGuid();
            var (nodeSender, nodeSession) = ConnectNode(nodeId);
            QueueSecretFor(nodeSender);
            var otherId = Guid.NewGuid();
            var (otherSender, otherSession) = ConnectNode(otherId);

            var isbPath = TheBaseAssets.MyScopeManager.GetISBPath("/", cdeSenderType.CDE_BACKCHANNEL, cdeSenderType.CDE_BACKCHANNEL, 2, nodeSession.cdeMID, false);
            var request = CreateRequest(isbPath, otherId);
            SetBody(request, "[{\"TOP\":\"CDE_PICKUP\"}]");
            TheCommCore.MyHttpService.cdeProcessPost(request);

            Assert.That(ResponseText(request), Does.Contain(Secret));
            AssertStillConnected(otherId, otherSender, otherSession);
        }

        [Test]
        public void AConnectNamingAnotherNodeInItsHeader_ConnectsTheNodeOfItsTelegram()
        {
            var nodeId = Guid.NewGuid();
            var (sender, session) = ConnectNode(nodeId);
            var newNodeId = Guid.NewGuid();

            var connect = CreateRequest(NewSessionPath(), nodeId);
            SetBody(connect, ConnectTelegram(newNodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeID()));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            Assert.That(connect.ErrorDescription, Is.Null);
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(newNodeId)?.MyTargetNodeChannel?.MySessionState, Is.SameAs(connect.SessionState));
            Assert.That(connect.SessionState.MyDevice, Is.EqualTo(newNodeId));
            AssertStillConnected(nodeId, sender, session);
        }

        [Test]
        public void AConnectWithAnotherScope_KeepsTheConnectionOfTheNodeItNamesOnARelayRoutingForeignScopes()
        {
            var host = TheBaseAssets.MyServiceHostInfo;
            Change(() => host.cdeNodeType, v => host.cdeNodeType = v, cdeNodeType.Relay);
            Change(() => host.AllowForeignScopeIDRouting, v => host.AllowForeignScopeIDRouting = v, true);
            var nodeId = Guid.NewGuid();
            var (sender, session) = ConnectNode(nodeId);
            QueueSecretFor(sender);

            var connect = CreateRequest(NewSessionPath(), nodeId);
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeIDFromEasyID(TheScopeManager.GenerateNewScopeID())));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            AssertStillConnected(nodeId, sender, session);
            Assert.That(PickUp(connect), Does.Not.Contain(Secret));
            Assert.That(connect.ErrorDescription, Does.StartWith("1717:"));
        }

        [Test]
        public void AConnectWithAnotherScope_KeepsTheConnectionOfTheNodeItNamesEvenWithMessagesInTheConnect()
        {
            var host = TheBaseAssets.MyServiceHostInfo;
            Change(() => host.AllowMessagesInConnect, v => host.AllowMessagesInConnect = v, true);
            RunAsCloudService(true);
            var nodeId = Guid.NewGuid();
            var (sender, session) = ConnectNode(nodeId);
            QueueSecretFor(sender);

            var connect = CreateRequest(NewSessionPath(), nodeId);
            var telegram = ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeIDFromEasyID(TheScopeManager.GenerateNewScopeID()));
            SetBody(connect, telegram.Substring(0, telegram.Length - 1) + ",{\"TOP\":\"CDE_PICKUP\"}]");
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            Assert.That(ResponseText(connect), Does.Not.Contain(Secret));
            AssertStillConnected(nodeId, sender, session);
            Assert.That(connect.ErrorDescription, Does.StartWith("1717:"));
        }

        [Test]
        public void AConnectWithAClientCertificateForTheScopeOfTheNode_TakesOverItsConnection()
        {
            var host = TheBaseAssets.MyServiceHostInfo;
            Change(() => host.ClientCertificateUsage, v => host.ClientCertificateUsage = v, 3);
            RunAsCloudService(true);
            // A certificate yields its scope as the host of a URI, lowercased, and the easy scope is case sensitive
            var scopeManager = (TheDefaultScopeManager)TheBaseAssets.MyScopeManager;
            Change(() => scopeManager.ScopeID, v => scopeManager.ScopeID = v, scopeManager.GetRealScopeIDFromEasyID(nodeScope.ToLowerInvariant()));
            var nodeId = Guid.NewGuid();
            var (sender, _) = ConnectNode(nodeId);
            QueueSecretFor(sender);

            // With usage 3 the scope in the certificate counts, not the one in the telegram
            var connect = CreateRequest(NewSessionPath(), nodeId);
            connect.ClientCert = ClientCertificateFor(nodeScope);
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeIDFromEasyID(TheScopeManager.GenerateNewScopeID())));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            Assert.That(connect.ErrorDescription, Is.Null);
            Assert.That(sender.MyTargetNodeChannel.MySessionState, Is.SameAs(connect.SessionState));
            Assert.That(PickUp(connect), Does.Contain(Secret));
        }

        [Test]
        public void AConnectWithAClientCertificateForAnotherScope_KeepsTheConnectionOfTheNodeItNames()
        {
            var host = TheBaseAssets.MyServiceHostInfo;
            Change(() => host.ClientCertificateUsage, v => host.ClientCertificateUsage = v, 3);
            RunAsCloudService(true);
            var nodeId = Guid.NewGuid();
            var (sender, session) = ConnectNode(nodeId);
            QueueSecretFor(sender);

            var connect = CreateRequest(NewSessionPath(), nodeId);
            connect.ClientCert = ClientCertificateFor(TheScopeManager.GenerateNewScopeID());
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeID()));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            AssertStillConnected(nodeId, sender, session);
            Assert.That(PickUp(connect), Does.Not.Contain(Secret));
            Assert.That(connect.ErrorDescription, Does.StartWith("1717:"));
        }

        // A node polling over HTTP takes its session from the NPA of every telegram it gets, read as older nodes
        // read it: without unescaping. Once the counter in the path had two digits, that broke.
        [Test]
        public void ANodePollingOverHttp_KeepsItsSessionInEveryTelegram()
        {
            var nodeId = Guid.NewGuid();
            var connect = CreateRequest(NewSessionPath(), nodeId);
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeID()));
            TheCommCore.MyHttpService.cdeProcessPost(connect);
            var session = connect.SessionState.cdeMID;
            var sender = TheQueuedSenderRegistry.GetSenderByGuid(nodeId);

            var npas = new List<string>();
            for (var i = 0; i < 6; i++)
            {
                for (var m = 0; m < i; m++)
                    QueueSecretFor(sender);
                var isbPath = TheBaseAssets.MyScopeManager.GetISBPath("/", cdeSenderType.CDE_BACKCHANNEL, cdeSenderType.CDE_BACKCHANNEL, 2 + i, session, false);
                var pickup = CreateRequest(isbPath, nodeId);
                SetBody(pickup, "[{\"TOP\":\"CDE_PICKUP\"}]");
                TheCommCore.MyHttpService.cdeProcessPost(pickup);
                Assert.That(pickup.ErrorDescription, Is.Null);
                npas.AddRange(TheDeviceMessage.DeserializeJSONToObject(ResponseText(pickup)).ConvertAll(t => t.NPA));
            }

            Assert.That(npas.Count, Is.GreaterThan(10));
            foreach (var npa in npas)
            {
                var parts = Encoding.UTF8.GetString(Convert.FromBase64String(npa.Substring("/ISB".Length))).Split('_');
                Assert.That(TheCommonUtils.CGuid(parts[3]), Is.EqualTo(session), npa);
            }
        }

        [Test]
        public void ABrowser_GetsItsSessionFromMyIsbConnectAndInitializesItsWebSocket()
        {
            var isbConnect = CreateRequest("/MYISBCONNECT", Guid.Empty);
            TheCommCore.MyHttpService.cdeProcessPost(isbConnect);
            var npa = TheCommonUtils.DeserializeJSONStringToObject<TheISBConnect>(ResponseText(isbConnect)).NPA;

            var init = CreateRequest(npa, Guid.Empty);
            SetBody(init, "[{\"MET\":0,\"TOP\":\"CDE_INITWS\",\"CNT\":0}]");
            TheCommCore.MyHttpService.cdeProcessPost(init);

            Assert.That(init.ErrorDescription, Is.Null);
            Assert.That(init.SessionState, Is.SameAs(isbConnect.SessionState));
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(isbConnect.SessionState.MyDevice)?.MyTargetNodeChannel?.MySessionState, Is.SameAs(isbConnect.SessionState));
        }

        [Test]
        public void AConnectWithAnotherScope_KeepsTheConnectionOfTheBrowserItNames()
        {
            RunAsCloudService(true);
            var isbConnect = CreateRequest("/MYISBCONNECT", Guid.Empty);
            TheCommCore.MyHttpService.cdeProcessPost(isbConnect);
            var browserId = isbConnect.SessionState.MyDevice;
            var browser = TheQueuedSenderRegistry.GetSenderByGuid(browserId);

            var connect = CreateRequest(NewSessionPath(), browserId);
            SetBody(connect, ConnectTelegram(browserId, TheBaseAssets.MyScopeManager.GetScrambledScopeIDFromEasyID(TheScopeManager.GenerateNewScopeID())));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            AssertStillConnected(browserId, browser, isbConnect.SessionState);
            Assert.That(connect.ErrorDescription, Does.StartWith("1717:"));
        }

        [Test]
        public void AConnectOfANodeInTheNodeWhitelist_IsAccepted([Values] bool onCloudService, [Values] bool withHeader)
        {
            var nodeId = Guid.NewGuid();
            AllowOnly(Guid.NewGuid(), nodeId);
            RunAsCloudService(onCloudService);

            var connect = CreateRequest(NewSessionPath(), withHeader ? nodeId : Guid.Empty);
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeID()));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            Assert.That(connect.ErrorDescription, Is.Null);
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(nodeId)?.MyTargetNodeChannel?.MySessionState, Is.SameAs(connect.SessionState));
        }

        [Test]
        public void AConnectOfANodeNotInTheNodeWhitelist_IsRejected([Values] bool onCloudService, [Values] bool withHeader)
        {
            AllowOnly(Guid.NewGuid());
            RunAsCloudService(onCloudService);
            var nodeId = Guid.NewGuid();

            // Over a WebSocket the node is named only in the telegram, never in a header.
            var connect = CreateRequest(NewSessionPath(), withHeader ? nodeId : Guid.Empty);
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeID()));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            Assert.That(connect.ErrorDescription, Does.StartWith("1718:"));
            Assert.That(connect.StatusCode, Is.EqualTo((int)eHttpStatusCode.AccessDenied));
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(nodeId), Is.Null);
        }

        [Test]
        public void AConnectNamingAWhitelistedNodeInItsHeader_IsRejectedForTheNodeOfItsTelegram()
        {
            var whitelistedId = Guid.NewGuid();
            AllowOnly(whitelistedId);
            var nodeId = Guid.NewGuid();

            var connect = CreateRequest(NewSessionPath(), whitelistedId);
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeID()));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            Assert.That(connect.ErrorDescription, Does.StartWith("1718:"));
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(nodeId), Is.Null);
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(whitelistedId), Is.Null);
        }

        [Test]
        public void AnEmptyNodeWhitelist_LetsNoNodeConnect()
        {
            AllowOnly();
            var nodeId = Guid.NewGuid();

            var connect = CreateRequest(NewSessionPath(), Guid.Empty);
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeID()));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            Assert.That(connect.ErrorDescription, Does.StartWith("1718:"));
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(nodeId), Is.Null);
        }

        [Test]
        public void ABrowser_GetsNoQSenderWithANodeWhitelist()
        {
            AllowOnly(Guid.NewGuid());

            var isbConnect = CreateRequest("/MYISBCONNECT", Guid.Empty);
            TheCommCore.MyHttpService.cdeProcessPost(isbConnect);

            Assert.That(TheCommonUtils.DeserializeJSONStringToObject<TheISBConnect>(ResponseText(isbConnect)).NPA, Is.Null.Or.Empty);
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(isbConnect.SessionState.MyDevice), Is.Null);
        }

        [Test]
        public void TheNodeWhitelist_LetsThisNodeConnectToOtherNodes()
        {
            AllowOnly(Guid.NewGuid());

            var sender = new TheQueuedSender();
            var channel = new TheChannelInfo(Guid.NewGuid(), TheBaseAssets.MyScopeManager.ScopeID, cdeSenderType.CDE_BACKCHANNEL, null);

            Assert.That(sender.StartSender(channel, null, false, null), Is.True);
        }

        [Test]
        public void AConnectOfABlacklistedNode_IsRejectedAlsoWhenOnlyItsTelegramNamesIt()
        {
            var nodeId = Guid.NewGuid();
            var host = TheBaseAssets.MyServiceHostInfo;
            Change(() => host.NodeBlacklist, v => host.NodeBlacklist = v, new HashSet<Guid> { nodeId });

            var connect = CreateRequest(NewSessionPath(), Guid.Empty);
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeID()));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            Assert.That(connect.ErrorDescription, Does.StartWith("1701:"));
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(nodeId), Is.Null);
        }

        private void AllowOnly(params Guid[] nodeIds)
        {
            var host = TheBaseAssets.MyServiceHostInfo;
            Change(() => host.NodeWhitelist, v => host.NodeWhitelist = v, new HashSet<Guid>(nodeIds));
        }

        private const string StatusToken = "TESTSTATUSTOKEN";

        private static readonly string[] PagesThatLoadFromOtherNodes = { "/CDEDIAG.ASPX", "/CDEHSI.ASPX", "/CDEKPIS.ASPX", "/CDESTATUS.JSON", "/CDESTATUS.ASPX" };

        // These pages used to write a scope to the session of whoever asked for another node, before they looked at the
        // StatusToken. The next heartbeat of a browser with that session then gave its QSender the scope.
        [Test]
        public void APageForAnotherNodeWithoutTheStatusToken_GivesTheBrowserNoScope([ValueSource(nameof(PagesThatLoadFromOtherNodes))] string page, [Values] bool onCloudService, [Values] bool withScopeInQuery)
        {
            RunAsCloudService(onCloudService);
            SetStatusToken(StatusToken);
            UseShortStreamFileTimeouts();
            var browser = ConnectBrowser();

            var request = RequestPage($"{page}?NID={Guid.NewGuid()}{(withScopeInQuery ? "&SID=" + nodeScope : "")}", browser);
            BrowserHeartbeat(browser);

            Assert.That(ResponseText(request), Is.EqualTo("Access denied"));
            Assert.That(browser.Session.SScopeID, Is.Null.Or.Empty);
            Assert.That(browser.Sender.MyTargetNodeChannel.RealScopeID, Is.Null.Or.Empty);
        }

        [Test]
        public void APageForAnotherNodeWithTheStatusToken_IsNotForwardedByACloudNode([ValueSource(nameof(PagesThatLoadFromOtherNodes))] string page)
        {
            RunAsCloudService(true);
            SetStatusToken(StatusToken);
            UseShortStreamFileTimeouts();
            var browser = ConnectBrowser();

            var request = RequestPage($"{page}?{StatusToken}&NID={Guid.NewGuid()}", browser);
            BrowserHeartbeat(browser);

            Assert.That(ResponseText(request), Is.EqualTo("Access denied"));
            Assert.That(browser.Session.SScopeID, Is.Null.Or.Empty);
            Assert.That(browser.Sender.MyTargetNodeChannel.RealScopeID, Is.Null.Or.Empty);
        }

        [Test]
        public void APageForAnotherNodeWithTheStatusToken_KeepsTheScopeOutOfTheSession([ValueSource(nameof(PagesThatLoadFromOtherNodes))] string page, [Values] bool withScopeInQuery)
        {
            SetStatusToken(StatusToken);
            UseShortStreamFileTimeouts();
            var browser = ConnectBrowser();

            var request = RequestPage($"{page}?{StatusToken}&NID={Guid.NewGuid()}{(withScopeInQuery ? "&SID=" + nodeScope : "")}", browser);
            BrowserHeartbeat(browser);

            Assert.That(ResponseText(request), Is.EqualTo("Node did not respond"));
            Assert.That(browser.Session.SScopeID, Is.Null.Or.Empty);
            Assert.That(browser.Sender.MyTargetNodeChannel.RealScopeID, Is.Null.Or.Empty);
        }

        // The other node takes no request data, and the query of the page holds the StatusToken of this node
        [Test]
        public void APageForAnotherNode_IsAskedForWithoutTheRequestData()
        {
            SetStatusToken(StatusToken);
            UseShortStreamFileTimeouts();
            var nodeId = Guid.NewGuid();
            var node = ConnectNode(nodeId);
            var browser = ConnectBrowser();

            RequestPage($"/CDESTATUS.ASPX?{StatusToken}&NID={nodeId}", browser);
            var sent = PickUp(node.Session);

            Assert.That(sent, Does.Contain("CDE_GETBLOB:"));
            Assert.That(sent, Does.Not.Contain(StatusToken));
        }

        // Only a login or a connect gives a QSender its scope, never a heartbeat with whatever its session carries
        [Test]
        public void AHeartbeat_GivesTheBrowserNotTheScopeOfItsSession([Values] bool onCloudService)
        {
            RunAsCloudService(onCloudService);
            var browser = ConnectBrowser();
            browser.Session.SScopeID = TheBaseAssets.MyScopeManager.GetScrambledScopeID();

            BrowserHeartbeat(browser);

            Assert.That(browser.Sender.MyTargetNodeChannel.RealScopeID, Is.Null.Or.Empty);
        }

        [Test]
        public void ALoginWithTheScope_GivesTheBrowserTheScope([Values] bool onCloudService)
        {
            RunAsCloudService(onCloudService);
            var host = TheBaseAssets.MyServiceHostInfo;
            Change(() => host.DisableRSAToBrowser, v => host.DisableRSAToBrowser = v, true);
            Change(() => host.IsUsingUserMapper, v => host.IsUsingUserMapper = v, false);
            var browser = ConnectBrowser();

            var login = PostToBrowserIsb(browser, $"[{{\"TOP\":\"CDE_SETESID{nodeScope}\"}}]");

            Assert.That(ResponseText(login), Does.Contain("LOGIN_SUCCESS"));
            Assert.That(browser.Sender.MyTargetNodeChannel.HasRScope(TheBaseAssets.MyScopeManager.ScopeID), Is.True);
        }

        [Test]
        public void ALoginWithAWrongScope_GivesTheBrowserNoScope()
        {
            var host = TheBaseAssets.MyServiceHostInfo;
            Change(() => host.DisableRSAToBrowser, v => host.DisableRSAToBrowser = v, true);
            Change(() => host.IsUsingUserMapper, v => host.IsUsingUserMapper = v, false);
            var browser = ConnectBrowser();

            var login = PostToBrowserIsb(browser, $"[{{\"TOP\":\"CDE_SETESID{TheScopeManager.GenerateNewScopeID()}\"}}]");

            Assert.That(ResponseText(login), Does.Not.Contain("LOGIN_SUCCESS"));
            // A failed login ends the session, and with it the QSender of the browser
            Assert.That(browser.Sender.MyTargetNodeChannel?.RealScopeID, Is.Null.Or.Empty);
        }

        // A cloud node without a scope of its own, like the Cloudgate, gives the browser the scope of the user
        [Test]
        public void ALoginOfAUserOnAnUnscopedCloudNode_GivesTheBrowserTheScopeOfTheUser()
        {
            RunAsCloudService(true);
            var scopeManager = (TheDefaultScopeManager)TheBaseAssets.MyScopeManager;
            Change(() => scopeManager.ScopeID, v => scopeManager.ScopeID = v, "");
            Change(() => scopeManager.IsScopingEnabled, v => scopeManager.IsScopingEnabled = v, false);
            var host = TheBaseAssets.MyServiceHostInfo;
            Change(() => host.DisableRSAToBrowser, v => host.DisableRSAToBrowser = v, true);
            var userScope = TheScopeManager.GenerateNewScopeID();
            var email = $"{Guid.NewGuid():N}@test.local";
            var user = new TheUserDetails
            {
                EMail = email,
                Name = "Test User",
                Password = TheBaseAssets.MySecrets.CreatePasswordHash("Secret-PW-1"),
                NodeScope = "ALL",
                AssignedEasyScope = scopeManager.GetScrambledScopeIDFromEasyID(userScope),
                AccessMask = 255,
            };
            TheUserManager.AddNewUser(user);
            undo.Add(() => TheUserManager.RemoveUser(user));
            var browser = ConnectBrowser();

            var login = PostToBrowserIsb(browser, $"[{{\"TOP\":\"CDE_LOGIN{email}:;:Secret-PW-1\"}}]");

            Assert.That(ResponseText(login), Does.Contain("LOGIN_SUCCESS"));
            Assert.That(browser.Sender.MyTargetNodeChannel.HasRScope(scopeManager.GetRealScopeIDFromEasyID(userScope)), Is.True);
        }

        private sealed record TheBrowser(TheRequestData IsbConnect, TheQueuedSender Sender, string Npa)
        {
            public TheSessionState Session => IsbConnect.SessionState;
        }

        private static TheBrowser ConnectBrowser()
        {
            var isbConnect = CreateRequest("/MYISBCONNECT", Guid.Empty);
            TheCommCore.MyHttpService.cdeProcessPost(isbConnect);
            var npa = TheCommonUtils.DeserializeJSONStringToObject<TheISBConnect>(ResponseText(isbConnect)).NPA;
            var sender = TheQueuedSenderRegistry.GetSenderByGuid(isbConnect.SessionState.MyDevice);
            Assert.That(sender?.MyTargetNodeChannel?.SenderType, Is.EqualTo(cdeSenderType.CDE_JAVAJASON));
            Assert.That(sender.MyTargetNodeChannel.RealScopeID, Is.Null.Or.Empty);
            return new TheBrowser(isbConnect, sender, npa);
        }

        private static TheRequestData PostToBrowserIsb(TheBrowser browser, string body)
        {
            var request = CreateRequest(browser.Npa, Guid.Empty);
            SetBody(request, body);
            TheCommCore.MyHttpService.cdeProcessPost(request);
            Assert.That(request.ErrorDescription, Is.Null);
            Assert.That(request.SessionState, Is.SameAs(browser.Session));
            return request;
        }

        private static void BrowserHeartbeat(TheBrowser browser)
        {
            PostToBrowserIsb(browser, "[{\"TOP\":\"CDE_PICKUP\"}]");
        }

        // A page outside the ISB with the cookie of the browser, as the browser itself would ask for it
        private static TheRequestData RequestPage(string pathAndQuery, TheBrowser browser)
        {
            var request = CreateRequest(pathAndQuery, Guid.Empty);
            request.HttpMethod = "GET";
            request.Header["Cookie"] = SessionCookieOf(browser.IsbConnect);
            TheCommCore.MyHttpService.cdeProcessPost(request);
            Assert.That(request.SessionState, Is.SameAs(browser.Session));
            return request;
        }

        private void SetStatusToken(string token)
        {
            var args = TheBaseAssets.MyCmdArgs;
            var hadToken = args.TryGetValue("StatusToken", out var previous);
            undo.Add(() =>
            {
                if (hadToken)
                    args["StatusToken"] = previous;
                else
                    args.Remove("StatusToken");
            });
            args["StatusToken"] = token;
        }

        // A page forwarded to a node that does not exist waits for it as long as these allow
        private void UseShortStreamFileTimeouts()
        {
            var timeouts = TheBaseAssets.MyServiceHostInfo.TO;
            Change(() => (WaitTime: timeouts.SFWaitTime, FailCount: timeouts.SFFailCount, RetryMod: timeouts.SFRetryMod), v => timeouts.SetSyncFileTO(v.WaitTime, v.FailCount, v.RetryMod), (WaitTime: 500u, FailCount: 1, RetryMod: 1));
        }

        private static X509Certificate2 ClientCertificateFor(string easyScope)
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=Test Node", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddUri(new Uri($"com.c-labs.cdescope://{easyScope}"));
            request.CertificateExtensions.Add(names.Build());
            return request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        }

        private static string SessionCookieOf(TheRequestData request)
        {
            var name = $"{TheBaseAssets.MyServiceHostInfo.cdeMID}CDESEID";
            return $"{name}={request.SessionState.StateCookies[name]}";
        }

        private static (TheQueuedSender Sender, TheSessionState Session) ConnectNode(Guid nodeId)
        {
            var session = TheBaseAssets.MySession.CreateSession(new TheRequestData { DeviceID = nodeId }, Guid.Empty);
            session.MyDevice = nodeId;
            TheBaseAssets.MySession.WriteSession(session);
            return (StartIncomingSender(nodeId, session), session);
        }

        private static void AssertStillConnected(Guid nodeId, TheQueuedSender sender, TheSessionState session)
        {
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(nodeId), Is.SameAs(sender));
            Assert.That(sender.MyTargetNodeChannel.MySessionState, Is.SameAs(session));
            Assert.That(session.HasExpired, Is.False);
        }

        private static void QueueSecretFor(TheQueuedSender sender)
        {
            var scopeId = TheBaseAssets.MyScopeManager.ScopeID;
            var message = new TSM("TestEngine", Secret) { QDX = 3, SID = TheBaseAssets.MyScopeManager.GetScrambledScopeID(scopeId, true) };
            sender.SendQueued(TheBaseAssets.MyScopeManager.AddScopeID("CDE_TEST_TOPIC", true, scopeId), message, false, Guid.Empty, null, scopeId, null);
        }

        // Whatever the connect got hold of, a pickup with its session hands it out.
        private static string PickUp(TheRequestData connect)
        {
            return connect.SessionState == null ? "" : PickUp(connect.SessionState);
        }

        private static string PickUp(TheSessionState session)
        {
            var isbPath = TheBaseAssets.MyScopeManager.GetISBPath("/", cdeSenderType.CDE_BACKCHANNEL, cdeSenderType.CDE_BACKCHANNEL, 3, session.cdeMID, false);
            var pickup = CreateRequest(isbPath, Guid.Empty);
            SetBody(pickup, "[{\"TOP\":\"CDE_PICKUP\"}]");
            TheCommCore.MyHttpService.cdeProcessPost(pickup);
            return ResponseText(pickup);
        }

        private static string NewSessionPath()
        {
            return TheBaseAssets.MyScopeManager.GetISBPath("/", cdeSenderType.CDE_BACKCHANNEL, cdeSenderType.CDE_BACKCHANNEL, 1, Guid.Empty, false);
        }

        private static string ConnectTelegram(Guid nodeId, string scrambledScopeId)
        {
            var telegram = new TheDeviceMessage { TOP = "CDE_CONNECT;:;", SID = scrambledScopeId, DID = nodeId.ToString() };
            return TheCommonUtils.SerializeObjectToJSONString(new List<TheDeviceMessage> { telegram });
        }

        private static void SetBody(TheRequestData request, string body)
        {
            request.PostData = Encoding.UTF8.GetBytes(body);
            request.PostDataLength = request.PostData.Length;
        }

        private static string ResponseText(TheRequestData request)
        {
            if (request.ResponseBuffer == null)
                return "";
            var buffer = request.ResponseBuffer;
            return buffer.Length > 2 && buffer[0] == 0x1f && buffer[1] == 0x8b
                ? TheCommonUtils.cdeDecompressToString(buffer)
                : Encoding.UTF8.GetString(buffer);
        }

        private static TheQueuedSender StartIncomingSender(Guid nodeId, TheSessionState session)
        {
            var sender = new TheQueuedSender();
            var channel = new TheChannelInfo(nodeId, TheBaseAssets.MyScopeManager.ScopeID, cdeSenderType.CDE_BACKCHANNEL, null)
            {
                MySessionState = session,
            };
            Assert.That(sender.StartSender(channel, null, true, null), Is.True);
            return sender;
        }

        private static TheRequestData CreateRequest(string path, Guid claimedNodeId)
        {
            return new TheRequestData
            {
                RequestUri = new Uri($"http://localhost:{TheBaseAssets.MyServiceHostInfo.MyStationPort}{path}"),
                HttpMethod = "POST",
                Header = new cdeConcurrentDictionary<string, string> { ["cdeDeviceID"] = claimedNodeId.ToString() },
            };
        }
    }
}
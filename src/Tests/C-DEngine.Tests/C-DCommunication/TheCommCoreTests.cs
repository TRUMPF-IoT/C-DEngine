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
using System.Text;

namespace CDEngine.Communication.Net45.Tests
{
    [TestFixture]
    public class TheCommCoreTests : TestHost
    {
        private const string Secret = "SECRET-PAYLOAD-123";

        private bool wasScopingEnabled;
        private string previousScopeId;
        private bool wasCloudService;

        [SetUp]
        public void InitTests()
        {
            StartHost();
            // A node without a scope refuses every ISB request before it looks at it, and the test host
            // loses the scope it sets before the application starts.
            var scopeManager = (TheDefaultScopeManager)TheBaseAssets.MyScopeManager;
            wasScopingEnabled = scopeManager.IsScopingEnabled;
            previousScopeId = scopeManager.ScopeID;
            scopeManager.ScopeID = scopeManager.GetRealScopeIDFromEasyID(TheScopeManager.GenerateNewScopeID());
            scopeManager.IsScopingEnabled = true;
            wasCloudService = TheBaseAssets.MyServiceHostInfo.IsCloudService;
        }

        [TearDown]
        public void ShutdownHost()
        {
            TheBaseAssets.MyServiceHostInfo.IsCloudService = wasCloudService;
            var scopeManager = (TheDefaultScopeManager)TheBaseAssets.MyScopeManager;
            scopeManager.ScopeID = previousScopeId;
            scopeManager.IsScopingEnabled = wasScopingEnabled;
            StopHost();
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
            TheBaseAssets.MyServiceHostInfo.IsCloudService = onCloudService;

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
            TheBaseAssets.MyServiceHostInfo.IsCloudService = onCloudService;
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
            TheBaseAssets.MyServiceHostInfo.IsCloudService = onCloudService;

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
            TheBaseAssets.MyServiceHostInfo.IsCloudService = true;

            var connect = CreateRequest(NewSessionPath(), Guid.Empty);
            SetBody(connect, ConnectTelegram(nodeId, TheBaseAssets.MyScopeManager.GetScrambledScopeID()));
            TheCommCore.MyHttpService.cdeProcessPost(connect);

            Assert.That(connect.ErrorDescription, Is.Null);
            Assert.That(TheQueuedSenderRegistry.GetSenderByGuid(nodeId), Is.Not.Null);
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

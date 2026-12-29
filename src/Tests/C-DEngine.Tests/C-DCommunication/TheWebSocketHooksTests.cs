// SPDX-FileCopyrightText: Copyright (c) 2009-2027 TRUMPF Laser GmbH, authors: C-Labs, Hyviva
//
// SPDX-License-Identifier: MPL-2.0

using C_DEngine.Tests.TestCommon;
using NUnit.Framework;
using nsCDEngine.Communication;
using nsCDEngine.ViewModels;
using System;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace CDEngine.Communication.Net45.Tests
{
    [TestFixture]
    public class TheWebSocketHooksTests : TestHost
    {
        [SetUp]
        public void InitTests() => StartHost();

        [TearDown]
        public void ShutdownHost() => StopHost();

        [Test]
        public async Task AHook_CanReadTheRequestThatOpenedTheSocket()
        {
            var path = $"/hook{Guid.NewGuid():N}";
            var certificate = new object();
            var request = new TheRequestData { RequestUri = new Uri($"https://localhost{path}"), ClientCert = certificate };
            var received = new TaskCompletionSource<TheRequestData>();
            Action<TheProcessMessage, object> hook = (message, _) => received.TrySetResult(TheCommCore.CustomWSHooks.GetRequestData(message.Cookie));
            TheCommCore.CustomWSHooks.RegisterEvent2(path, hook);
            try
            {
                await TheQueuedSenderRegistry.ProcessWSRequest(new OneMessageSocket(), request);

                Assert.That(await Task.WhenAny(received.Task, Task.Delay(5000)), Is.SameAs(received.Task));
                Assert.That(received.Task.Result, Is.SameAs(request));
                Assert.That(received.Task.Result.ClientCert, Is.SameAs(certificate));
            }
            finally
            {
                TheCommCore.CustomWSHooks.UnregisterEvent2(path, hook);
            }
        }

        [Test]
        public void GetRequestData_ReturnsNullForOtherSenders()
        {
            Assert.That(TheCommCore.CustomWSHooks.GetRequestData(new object()), Is.Null);
            Assert.That(TheCommCore.CustomWSHooks.GetRequestData(null), Is.Null);
        }

        private sealed class OneMessageSocket : WebSocket
        {
            private bool sent;

            public override WebSocketCloseStatus? CloseStatus => null;
            public override string CloseStatusDescription => null;
            public override string SubProtocol => null;
            public override WebSocketState State => WebSocketState.Open;

            public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
            {
                var result = sent
                    ? new WebSocketReceiveResult(0, WebSocketMessageType.Close, true)
                    : new WebSocketReceiveResult(1, WebSocketMessageType.Binary, true);
                sent = true;
                return Task.FromResult(result);
            }

            public override void Abort() { }
            public override void Dispose() { }
            public override Task CloseAsync(WebSocketCloseStatus closeStatus, string statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
            public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
            public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) => Task.CompletedTask;
        }
    }
}

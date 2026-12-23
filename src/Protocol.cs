using System;
using System.Net;
using System.Net.Sockets;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Campus
{
    static class Protocol
    {
        // Optional loopback-only challenge. No cookies, credentials, TLS exceptions or external targets.
        static void Send(NetworkStream s, string text)
        {
            var data = Encoding.ASCII.GetBytes(text);
            s.Write(data, 0, data.Length);
        }

        static string Headers(NetworkStream s)
        {
            var b = new StringBuilder();
            while (b.Length < 8192)
            {
                int x = s.ReadByte();
                if (x < 0)
                    break;
                b.Append((char)x);
                int n = b.Length;
                if (n >= 4 && b[n - 4] == '\r' && b[n - 3] == '\n' && b[n - 2] == '\r' && b[n - 1] == '\n')
                    return b.ToString();
            }

            throw new IOException();
        }

        public static bool Verify(int port, int pid, string path, TcpListener local, CancellationToken ct)
        {
            string nonce = Guid.NewGuid().ToString("N"), secret = Guid.NewGuid().ToString("N");
            string target = local.LocalEndpoint.ToString();
            int actual;
            using (var client = new TcpClient())
            using (ct.Register(() =>
            {
                client.Close();
                local.Stop();
            }))
            {
                if (Native.Detect(port, out actual) != path || pid != actual || path == "")
                    return false;
                client.Connect(IPAddress.Loopback, port);
                client.SendTimeout = client.ReceiveTimeout = 3000;
                var s = client.GetStream();
                if (Native.Detect(port, out actual) != path || pid != actual)
                    return false;
                Send(s, "GET http://" + target + "/" + nonce + " HTTP/1.1\r\nHost: " + target + "\r\nConnection: close\r\n\r\n");
                var accept = local.AcceptTcpClientAsync();
                if (!accept.Wait(3500))
                    return false;
                using (var peer = accept.Result)
                using (ct.Register(peer.Close))
                {
                    peer.ReceiveTimeout = peer.SendTimeout = 2000;
                    var incoming = peer.GetStream();
                    if (!Headers(incoming).StartsWith("GET /" + nonce + " HTTP/1."))
                        return false;
                    Send(incoming, "HTTP/1.1 200 OK\r\nContent-Length: 32\r\nConnection: close\r\n\r\n" + secret);
                }

                if (!Headers(s).StartsWith("HTTP/1.1 200 "))
                    return false;
                var received = new byte[32];
                int pos = 0;
                while (pos < 32)
                {
                    int n = s.Read(received, pos, 32 - pos);
                    if (n == 0)
                        return false;
                    pos += n;
                }

                return Encoding.ASCII.GetString(received) == secret;
            }
        }
    }

    partial class Window
    {
        async void VerifyHttp()
        {
            int n, pid;
            if (Rules.Port(port.Text, false, out n) != "" || draftOwner == "" || Native.Detect(n, out pid) != draftOwner)
            {
                Say("请先检测端口并确认监听程序。");
                return;
            }

            string path = draftOwner;
            int v = version;
            var ct = scan.Token;
            var server = new TcpListener(IPAddress.Loopback, 0)
            {
                ExclusiveAddressUse = true
            };
            try
            {
                server.Start(1);
                if (!Ask("向已确认的 127.0.0.1:" + n + " 发送一条 HTTP 请求，目标为本机临时服务 http://" + server.LocalEndpoint + "/（随机路径）。\n不带凭据。客户端可能按自己的规则转发请求。继续？"))
                    return;
                if (v != version || ct.IsCancellationRequested)
                    return;
                probeResult.Text = "正在验证本机 HTTP 转发…";
                bool ok = await Task.Run(() => Protocol.Verify(n, pid, path, server, ct), ct);
                if (v == version && !ct.IsCancellationRequested)
                    probeResult.Text = ok ? "HTTP 代理已验证  ·  仅本机回环转发，网页未测试。" : "已监听，协议未确认。客户端可能阻止回环访问。";
            }
            catch
            {
                if (v == version && !ct.IsCancellationRequested)
                    probeResult.Text = "协议未确认  ·  本机请求失败或超时。";
            }
            finally
            {
                server.Stop();
            }
        }
    }
}

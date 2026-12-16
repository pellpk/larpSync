// larpSync extension: a plain pipe between Arma (callExtension) and larpSync apps (TCP).
//
// Apps connect to a TCP port this DLL listens on. Both sides send one message per line, each message being
// an SQF array written out as text, e.g.  ["u","F-16C_50",1,[1000,2000,350],...]  so SQF can read it with
// parseSimpleArray and the apps can read Arma's lines the same way.
//
// Several apps can be connected at once (the DCS sync and every pilot's radio). Each must first send
//   ["auth","<key>", ...]
// with the key the server was started with (empty key = anyone may connect). Until then nothing it sends
// reaches Arma. Lines Arma sends go to every authenticated app.
//
// SQF commands (callExtension with arguments):
//   "larpSync" callExtension ["start", [port, "bind address", "key"]]   listen (default 50150 on 127.0.0.1)
//   "larpSync" callExtension ["poll", []]       next line as "<app id>|<line>", "" when none
//                                              (return code = lines still waiting). An app joining or leaving
//                                              shows up as "<id>|[""join""]" / "<id>|[""bye""]"
//   "larpSync" callExtension ["send", [anyArray]]                       queue one line for every app
//   "larpSync" callExtension ["status", []]     ["stopped"|"listening", apps connected, in, out]
//   "larpSync" callExtension ["stop", []]
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <atomic>
#include <cstdio>
#include <cstring>
#include <deque>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

namespace {

const size_t kMaxQueued = 5000;          // per direction; oldest lines are dropped beyond this

std::mutex g_inMx, g_outMx;
std::deque<std::string> g_in;            // lines from the app, waiting for SQF to poll them
std::deque<std::string> g_out;           // lines from SQF, waiting to be sent to the app
std::atomic<bool> g_running{false};
std::atomic<int> g_apps{0};              // authenticated apps connected
std::thread g_thread;
const size_t kMaxClients = 16;

void pushIn(std::string&& s) {
    std::lock_guard<std::mutex> l(g_inMx);
    if (g_in.size() >= kMaxQueued) g_in.pop_front();
    g_in.push_back(std::move(s));
}

bool sendAll(SOCKET s, const std::string& data) {
    size_t done = 0;
    while (done < data.size()) {
        int n = ::send(s, data.data() + done, (int)(data.size() - done), 0);
        if (n == SOCKET_ERROR) return false;
        done += (size_t)n;
    }
    return true;
}

struct Client {
    SOCKET s;
    int id;
    bool authed;
    ULONGLONG since;
    std::string buf;
};

std::string authPrefix(const std::string& key) {             // ["auth","<key>"  with quotes doubled like SQF
    std::string k;
    for (char c : key) { k += c; if (c == '"') k += '"'; }
    return "[\"auth\",\"" + k + "\"";
}

void netLoop(int port, std::string bind, std::string key) {
    WSADATA wsa;
    if (WSAStartup(MAKEWORD(2, 2), &wsa) != 0) { g_running = false; return; }
    SOCKET ls = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    BOOL yes = TRUE;
    setsockopt(ls, SOL_SOCKET, SO_REUSEADDR, (const char*)&yes, sizeof(yes));
    sockaddr_in addr{};
    addr.sin_family = AF_INET;
    addr.sin_port = htons((u_short)port);
    if (inet_pton(AF_INET, bind.c_str(), &addr.sin_addr) != 1) addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    if (::bind(ls, (sockaddr*)&addr, sizeof(addr)) == SOCKET_ERROR || listen(ls, 8) == SOCKET_ERROR) {
        closesocket(ls); WSACleanup(); g_running = false; return;
    }
    const std::string prefix = authPrefix(key);
    std::vector<Client> clients;
    int nextId = 1;
    char tmp[65536];

    auto drop = [&](size_t i) {
        if (clients[i].authed) { pushIn(std::to_string(clients[i].id) + "|[\"bye\"]"); --g_apps; }
        closesocket(clients[i].s);
        clients.erase(clients.begin() + (long)i);
    };

    while (g_running) {
        fd_set rd; FD_ZERO(&rd); FD_SET(ls, &rd);
        for (auto& c : clients) FD_SET(c.s, &rd);
        timeval tv{0, 20000};                                   // 20 ms
        int r = select(0, &rd, nullptr, nullptr, &tv);
        if (r > 0 && FD_ISSET(ls, &rd)) {
            SOCKET n = accept(ls, nullptr, nullptr);
            if (n != INVALID_SOCKET) {
                if (clients.size() >= kMaxClients) closesocket(n);
                else {
                    BOOL nd = TRUE; setsockopt(n, IPPROTO_TCP, TCP_NODELAY, (const char*)&nd, sizeof(nd));
                    clients.push_back(Client{n, nextId++, false, GetTickCount64(), {}});
                }
            }
        }
        for (size_t i = 0; i < clients.size();) {
            Client& c = clients[i];
            bool dead = false;
            if (r > 0 && FD_ISSET(c.s, &rd)) {
                int n = recv(c.s, tmp, sizeof(tmp), 0);
                if (n <= 0) dead = true;
                else {
                    c.buf.append(tmp, (size_t)n);
                    if (c.buf.size() > (1u << 20)) dead = true;  // a 1 MB line is not ours
                    size_t p;
                    while (!dead && (p = c.buf.find('\n')) != std::string::npos) {
                        std::string line = c.buf.substr(0, p);
                        c.buf.erase(0, p + 1);
                        if (!line.empty() && line.back() == '\r') line.pop_back();
                        if (line.empty()) continue;
                        if (!c.authed) {
                            bool ok = line.compare(0, prefix.size(), prefix) == 0 &&
                                      line.size() > prefix.size() &&
                                      (line[prefix.size()] == ',' || line[prefix.size()] == ']');
                            if (!ok) { sendAll(c.s, "[\"auth\",\"bad\"]\n"); dead = true; break; }
                            c.authed = true; ++g_apps;
                            sendAll(c.s, "[\"auth\",\"ok\"," + std::to_string(c.id) + "]\n");
                            pushIn(std::to_string(c.id) + "|[\"join\"]");
                        } else {
                            pushIn(std::to_string(c.id) + "|" + line);
                        }
                    }
                }
            }
            if (!dead && !c.authed && GetTickCount64() - c.since > 5000) dead = true;   // never authenticated
            if (dead) drop(i); else ++i;
        }
        std::deque<std::string> out;                            // what SQF queued goes to every app
        { std::lock_guard<std::mutex> l(g_outMx); out.swap(g_out); }
        if (!out.empty()) {
            std::string data;
            for (auto& s : out) { data += s; data += '\n'; }
            for (size_t i = 0; i < clients.size();) {
                if (clients[i].authed && !sendAll(clients[i].s, data)) drop(i); else ++i;
            }
        }
    }
    for (auto& c : clients) closesocket(c.s);
    clients.clear();
    g_apps = 0;
    closesocket(ls);
    WSACleanup();
}

void stopNet() {
    if (!g_running) return;
    g_running = false;
    if (g_thread.joinable()) g_thread.join();
}

void put(char* output, unsigned int outputSize, const std::string& s) {
    if (outputSize == 0) return;
    size_t n = s.size() < outputSize - 1 ? s.size() : outputSize - 1;
    memcpy(output, s.data(), n);
    output[n] = 0;
}

std::string unquote(const char* a) {                            // Arma passes string arguments in quotes
    std::string s(a ? a : "");
    if (s.size() >= 2 && s.front() == '"' && s.back() == '"') {
        std::string o;
        for (size_t i = 1; i + 1 < s.size(); ++i) {
            o += s[i];
            if (s[i] == '"' && i + 2 < s.size() && s[i + 1] == '"') ++i;
        }
        return o;
    }
    return s;
}

}  // namespace

extern "C" {

__declspec(dllexport) void __stdcall RVExtensionVersion(char* output, unsigned int outputSize) {
    put(output, outputSize, "larpSync 0.2.0");
}

__declspec(dllexport) void __stdcall RVExtension(char* output, unsigned int outputSize, const char*) {
    put(output, outputSize, "use callExtension with arguments");
}

__declspec(dllexport) int __stdcall RVExtensionArgs(char* output, unsigned int outputSize, const char* function,
                                                    const char** argv, unsigned int argc) {
    std::string f(function ? function : "");
    if (f == "poll") {
        std::lock_guard<std::mutex> l(g_inMx);
        if (g_in.empty()) { put(output, outputSize, ""); return 0; }
        if (g_in.front().size() >= outputSize) {               // too long for Arma's buffer: drop it
            g_in.pop_front();
            put(output, outputSize, "[\"err\",\"line too long\"]");
            return (int)g_in.size();
        }
        put(output, outputSize, g_in.front());
        g_in.pop_front();
        return (int)g_in.size();
    }
    if (f == "send") {
        if (argc < 1) { put(output, outputSize, "no data"); return -1; }
        std::string line = argv[0] ? argv[0] : "";
        if (!line.empty() && line.front() == '"') line = unquote(argv[0]);
        for (auto& c : line) if (c == '\n' || c == '\r') c = ' ';
        std::lock_guard<std::mutex> l(g_outMx);
        if (g_out.size() >= kMaxQueued) g_out.pop_front();
        g_out.push_back(std::move(line));
        put(output, outputSize, "ok");
        return 0;
    }
    if (f == "start") {
        if (g_running) { put(output, outputSize, "already running"); return 1; }
        int port = argc >= 1 ? atoi(unquote(argv[0]).c_str()) : 50150;
        if (port <= 0 || port > 65535) port = 50150;
        std::string bind = argc >= 2 ? unquote(argv[1]) : "127.0.0.1";
        std::string key = argc >= 3 ? unquote(argv[2]) : "";
        g_running = true;
        g_thread = std::thread(netLoop, port, bind, key);
        put(output, outputSize, "listening on " + bind + ":" + std::to_string(port));
        return 0;
    }
    if (f == "status") {
        size_t ni, no;
        { std::lock_guard<std::mutex> l(g_inMx); ni = g_in.size(); }
        { std::lock_guard<std::mutex> l(g_outMx); no = g_out.size(); }
        const char* st = !g_running ? "stopped" : "listening";
        put(output, outputSize, std::string("[\"") + st + "\"," + std::to_string(g_apps.load()) + "," +
                                std::to_string(ni) + "," + std::to_string(no) + "]");
        return 0;
    }
    if (f == "stop") {
        stopNet();
        { std::lock_guard<std::mutex> l(g_inMx); g_in.clear(); }
        { std::lock_guard<std::mutex> l(g_outMx); g_out.clear(); }
        put(output, outputSize, "stopped");
        return 0;
    }
    put(output, outputSize, "unknown command");
    return -1;
}

}  // extern "C"

BOOL WINAPI DllMain(HINSTANCE, DWORD reason, LPVOID reserved) {
    if (reason == DLL_PROCESS_DETACH && reserved == nullptr) {   // FreeLibrary, not process exit
        g_running = false;
        if (g_thread.joinable()) g_thread.detach();
    }
    return TRUE;
}

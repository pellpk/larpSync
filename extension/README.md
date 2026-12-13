# rSync_x64.dll

Built with MinGW (no Visual C++ needed), statically linked so it needs nothing else installed:

    x86_64-w64-mingw32-g++ -std=c++17 -O2 -shared -static -static-libgcc -static-libstdc++ -o rSync_x64.dll rsync.cpp -lws2_32 -Wl,--kill-at

The built DLL lives in `arma/@rSync/`.

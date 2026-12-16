import os, struct, hashlib, sys, time
def pack(src, out, prefix):
    files=[]
    for root,_,fs in os.walk(src):
        for f in sorted(fs):
            p=os.path.join(root,f); files.append((os.path.relpath(p,src).replace('/','\\'), open(p,'rb').read()))
    h=bytearray(b'\0'+struct.pack('<5I',0x56657273,0,0,0,0)+b'prefix\0'+prefix.encode()+b'\0\0')
    ts=int(time.time())
    for n,d in files: h+=n.encode()+b'\0'+struct.pack('<5I',0,len(d),0,ts,len(d))
    h+=b'\0'+struct.pack('<5I',0,0,0,0,0)
    body=bytes(h)+b''.join(d for _,d in files)
    open(out,'wb').write(body+b'\0'+hashlib.sha1(body).digest())
    return [n for n,_ in files]
if __name__=='__main__':
    os.makedirs('arma/@larpSync/addons',exist_ok=True)
    print(pack('arma/src/larpsync','arma/@larpSync/addons/larpsync.pbo','larpsync'))
    import shutil
    if os.path.exists('extension/larpSync_x64.dll'): shutil.copy('extension/larpSync_x64.dll','arma/@larpSync/larpSync_x64.dll')
    open('arma/@larpSync/mod.cpp','w').write('name = "larpSync";\nauthor = "rakostar";\noverview = "Links Arma 3 with DCS World through the larpSync app.";\n')

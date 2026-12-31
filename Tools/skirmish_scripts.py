# Reads the skirmish scripts from an installed copy of Zero Hour and writes them out as JSON to look things up in.
# The output is the game's data: keep it out of the repo.
#   python Tools/skirmish_scripts.py "<game folder>" "<output.json outside the repo>"
# Copyright 2025 Electronic Arts Inc. Modified 2026: the file layout is ported from DataChunk.cpp, Scripts.cpp and SidesList.cpp.
# GPL v3 or later, see LICENSE. Additional terms under GPL section 7 apply: see NOTICE.md.
import collections,json,os,struct,sys
G=os.path.join(sys.argv[1],'Data','Scripts','SkirmishScripts.scb')
d=open(G,'rb').read(); print(d[:4],file=sys.stderr); p=4; n,=struct.unpack_from('<i',d,p); p+=4; names={}
for _ in range(n):
    l=d[p]; s=d[p+1:p+1+l].decode('latin1'); p+=1+l; i,=struct.unpack_from('<I',d,p); p+=4; names[i]=s
class R:
    def __init__(s,p,e): s.p=p; s.e=e
    def g(s,f):
        v=struct.unpack_from('<'+f,d,s.p)[0]; s.p+=struct.calcsize('<'+f); return v
    def s(s):
        l=s.g('H'); v=d[s.p:s.p+l].decode('latin1'); s.p+=l; return v
    def key(s): return names[s.g('I')>>8]
    def dict(s):
        o={}
        for _ in range(s.g('H')):
            k=s.g('I'); t=k&255; k=names[k>>8]
            if t==0:o[k]=bool(s.g('B'))
            elif t==1:o[k]=s.g('i')
            elif t==2:o[k]=s.g('f')
            elif t==3:o[k]=s.s()
            else:
                l=s.g('H'); o[k]=d[s.p:s.p+2*l].decode('utf-16le'); s.p+=2*l
        return o
def chunks(p,e):
    while p<e:
        i,v,z=struct.unpack_from('<IHi',d,p); yield names[i],v,R(p+10,p+10+z); p+=10+z
def params(r):
    o=[]
    for _ in range(r.g('i')):
        t=r.g('i')
        o.append((t,(r.g('f'),r.g('f'),r.g('f'))) if t==16 else (t,r.g('i'),round(r.g('f'),4),r.s()))
    return o
def script(r,v):
    o=dict(name=r.s(),comment=r.s(),cc=r.s(),ac=r.s(),active=r.g('B'),once=r.g('B'),easy=r.g('B'),normal=r.g('B'),hard=r.g('B'),sub=r.g('B'),ors=[],do=[],otherwise=[])
    o['delay']=r.g('i') if v>=2 else 0
    for n,v2,c in chunks(r.p,r.e):
        if n=='OrCondition':
            a=[]
            for n3,v3,c3 in chunks(c.p,c.e): t=c3.g('i'); nm=c3.key() if v3>=4 else t; a.append((nm,params(c3)))
            o['ors'].append(a)
        elif n in('ScriptAction','ScriptActionFalse'):
            t=c.g('i'); nm=c.key() if v2>=2 else t; o['do' if n=='ScriptAction' else 'otherwise'].append((nm,params(c)))
        else: raise Exception(n)
    return o
def slist(p,e):
    o=[]
    for n,v,r in chunks(p,e):
        if n=='Script': o.append(script(r,v))
        elif n=='ScriptGroup':
            g=dict(group=r.s(),active=r.g('B'),sub=r.g('B') if v>=2 else 0); g['scripts']=slist(r.p,r.e); o.append(g)
        else: raise Exception(n)
    return o
lists=[];players=[];teams=[]
for n,v,r in chunks(p,len(d)):
    print(n,v,r.e-r.p,file=sys.stderr)
    if n=='PlayerScriptsList': lists=[slist(c.p,c.e) for m,v2,c in chunks(r.p,r.e)]
    elif n=='ScriptsPlayers':
        rd=r.g('i') if v>=2 else 0
        for _ in range(r.g('i')): nm=r.s(); players.append((nm,r.dict() if rd else {}))
    elif n=='ScriptTeams':
        while r.p<r.e: teams.append(r.dict())
json.dump(dict(lists=lists,players=players,teams=teams),open(sys.argv[2],'w'))
def walk(l,on=True):
    for s in l:
        if 'group' in s: yield from walk(s['scripts'])
        else: yield s
for (nm,_),l in zip(players,lists):
    a=list(walk(l)); print(nm,len(a),'scripts; teams',sum(t.get('teamOwner')==nm for t in teams))

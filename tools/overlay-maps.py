# Makes the detail maps for QuestShade's overlays. Everything is grown / simulated here, no outside pictures.
import numpy as np, subprocess, sys, math
OUT=sys.argv[1]; N=2048; rng=np.random.default_rng(7)
def save(name,ch):
    a=np.stack([np.clip(c,0,1) for c in ch],-1); n=a.shape[0]
    p=subprocess.run(['ffmpeg','-v','error','-y','-f','rawvideo','-pix_fmt','rgba','-s',f'{n}x{n}','-i','-',f'{OUT}/{name}.png'],input=(a[::-1]*255+.5).astype(np.uint8).tobytes()); print(name,p.returncode,flush=True)
def blur(a,s):
    n=a.shape[0]; f=np.fft.fftfreq(n)[:,None]; g=np.fft.rfftfreq(n)[None]
    return np.fft.irfft2(np.fft.rfft2(a)*np.exp(-2*(math.pi*s)**2*(f*f+g*g)),a.shape)
def fbm(n,beta,lo=1,seed=None):
    r=np.random.default_rng(seed if seed is not None else rng.integers(1<<30)); f=np.fft.fftfreq(n)[:,None]*n; g=np.fft.rfftfreq(n)[None]*n
    k=np.sqrt(f*f+g*g); k[0,0]=1; s=np.fft.rfft2(r.standard_normal((n,n)))*k**(-beta)*(k>=lo); a=np.fft.irfft2(s,(n,n)); return (a-a.mean())/a.std()
def ss(a,b,x): t=np.clip((x-a)/(b-a),0,1); return t*t*(3-2*t)
def normal(h,k):
    gx=(np.roll(h,-1,1)-np.roll(h,1,1))*k; gy=(np.roll(h,-1,0)-np.roll(h,1,0))*k; l=np.sqrt(gx*gx+gy*gy+1); return .5-.5*gx/l,.5-.5*gy/l
# Tapered line, rounded top, kept as the highest of everything drawn. Optional second map keeps a value (growth time).
def seg(H,x0,y0,x1,y1,w0,w1,h0,h1,T=None,t=0,soft=1.0):
    n=H.shape[0]; w=max(w0,w1)+2; xa=int(max(0,min(x0,x1)-w)); xb=int(min(n,max(x0,x1)+w+1)); ya=int(max(0,min(y0,y1)-w)); yb=int(min(n,max(y0,y1)+w+1))
    if xa>=xb or ya>=yb: return
    X=np.arange(xa,xb)[None]+.5; Y=np.arange(ya,yb)[:,None]+.5; dx=x1-x0; dy=y1-y0; L=dx*dx+dy*dy+1e-6
    u=np.clip(((X-x0)*dx+(Y-y0)*dy)/L,0,1); d=np.sqrt((X-x0-u*dx)**2+(Y-y0-u*dy)**2); wd=w0+(w1-w0)*u
    v=(h0+(h1-h0)*u)*np.clip(1-(d/(wd+soft))**2,0,1)**.6; R=H[ya:yb,xa:xb]
    if T is not None: S=T[ya:yb,xa:xb]; m=v>R; S[m]=np.minimum(S[m],t)
    np.maximum(R,v,out=R)
yy,xx=np.mgrid[0:N,0:N].astype(np.float32)/N

def frost():
    H=np.zeros((N,N),np.float32); T=np.full((N,N),9.,np.float32); own=np.zeros((N//4,N//4),np.int32); C=N/2
    def depth(x,y): return 1-max(abs(x-C),abs(y-C))/C*.55-math.hypot(x-C,y-C)/C*.45
    def branch(x,y,a,L,w,h,lv,idn,curl):
        st=6 if lv==0 else 4; n=int(L/st); ph=rng.uniform(0,6.28); fr=rng.uniform(.02,.05); wav=rng.uniform(.004,.016)*(1.6 if lv else 1); gap=0
        for i in range(n):
            q=1-i/n; a+=curl*st+math.sin(i*fr*2.2+ph)*wav+rng.normal(0,.016 if lv==0 else .02); X=x+math.cos(a)*st; Y=y+math.sin(a)*st; cx,cy=int(X/4),int(Y/4)
            if 0<=cx<N//4 and 0<=cy<N//4:
                o=own[cy,cx]
                if o and o!=idn and i>2: return
                own[cy,cx]=idn
            elif i>60: return
            dpt=depth(X,Y); seg(H,x,y,X,Y,w*q+.5,w*(q-1/n)+.5,h*(.45+.55*q),h*(.45+.55*q),T,dpt)
            x,y=X,Y
            if gap>0: gap-=1; continue
            if rng.random()<.012: gap=int(rng.uniform(2,7))
            if lv<3 and i>1 and i%(2 if lv==0 else 3 if lv==1 else 5)==0 and rng.random()<(.97 if lv==0 else .85 if lv==1 else .45):
                env=.55+.45*math.sin(i*fr*3+ph*2)+.25*math.sin(i*fr*9+ph)
                for side in ((1,) if rng.random()<.07 else (-1,) if rng.random()<.07 else (1,-1)):
                    l=L*(.34 if lv==0 else .36)*(q**.6)*min(1,i/(n*.1+1))*env*rng.uniform(.7,1.12)
                    if l>9: branch(x,y,a+side*rng.normal(.84,.06),l,w*.5,h*rng.uniform(.55,.85),lv+1,idn,-side*rng.uniform(.0005,.0035))
    ns=110; order=rng.permutation(ns)
    for k,i in enumerate(order):
        p=(i+rng.uniform(.1,.9))/ns*4; e=int(p); f=(p-e)*N; x,y,a=[(f,-8,math.pi/2),(N+8,f,math.pi),(N-f,N+8,-math.pi/2),(-8,N-f,0)][e%4]
        a+=rng.normal(0,.62); branch(x,y,a,rng.uniform(300,900)*(1.1 if k<26 else .62),rng.uniform(1.8,3.6),rng.uniform(.75,1),0,k+1,rng.normal(0,.0026))
    # Fine ice skin between the ferns: small crystal plates.
    S=N//4; pts=rng.uniform(0,S,(5200,2)); g=np.zeros((S,S),np.float32); best=np.full((S,S),1e9); sec=np.full((S,S),1e9); idm=np.zeros((S,S),np.int32)
    for i,(px,py) in enumerate(pts):
        r=22; xa,xb=max(0,int(px-r)),min(S,int(px+r)); ya,yb=max(0,int(py-r)),min(S,int(py+r)); d=np.hypot(np.arange(xa,xb)[None]+.5-px,np.arange(ya,yb)[:,None]+.5-py)
        b=best[ya:yb,xa:xb]; s=sec[ya:yb,xa:xb]; m=d<b; s[:]=np.where(m,b,np.minimum(s,d)); b[m]=d[m]; idm[ya:yb,xa:xb][m]=i
    ramp=rng.uniform(.2,1,5200)[idm]; plates=np.clip((sec-best)/3,0,1)*ramp; up=lambda a:blur(np.kron(a,np.ones((4,4))),2.2)
    skin=up(plates)*.22+.05*np.clip(fbm(N,.9,60),-1,2)
    dp=1-np.maximum(abs(xx-.5),abs(yy-.5))*2*.55-np.hypot(xx-.5,yy-.5)*2*.45
    wob=fbm(N,1.6,3)*.035; th=np.minimum(blur(np.minimum(T,dp+.16),2),dp+.13+wob)
    h=np.maximum(H*.95,skin); nx,ny=normal(blur(h,.8),5.); save('QSOvFrost',[nx,ny,h,th])

def blood():
    F=np.zeros((N,N),np.float32)
    def drop(x,y,r,a=0,e=1):
        R=r*max(e,1)+3; xa,xb=int(max(0,x-R)),int(min(N,x+R)); ya,yb=int(max(0,y-R)),int(min(N,y+R))
        if xa>=xb or ya>=yb: return
        X=np.arange(xa,xb)[None]+.5-x; Y=np.arange(ya,yb)[:,None]+.5-y; u=(X*math.cos(a)+Y*math.sin(a))/max(e,1); v=-X*math.sin(a)+Y*math.cos(a)
        # fatter at the front, pointed at the back, like a drop that hit at an angle
        k=1+.35*np.clip(-u/r,0,1)*(e>1.3); d=np.sqrt(u*u+(v*k)**2)/r; F[ya:yb,xa:xb]+=1.5*np.clip(1-d*d*.62,0,1)**2
    def splat(cx,cy,R,aim,spread,n):
        for _ in range(int(R/5)): a=rng.uniform(0,6.28); q=rng.beta(1.2,2.6)*R*.75; drop(cx+math.cos(a)*q,cy+math.sin(a)*q,rng.uniform(.09,.3)*R,rng.uniform(0,3.1),rng.uniform(1,1.28))
        for _ in range(int(n*.045)): # threads thrown out of the main hit
            a=aim+rng.normal(0,spread); L=R*rng.uniform(.5,1.7); w=rng.uniform(1.5,R*.05+2); x,y=cx+math.cos(a)*R*.4,cy+math.sin(a)*R*.4; m=int(L/6); b=rng.normal(0,.004)
            for i in range(m):
                q=i/m; a+=b; x+=math.cos(a)*6; y+=math.sin(a)*6
                if rng.random()<.93-q*.55: drop(x,y,w*(1-q*.75)*rng.uniform(.8,1.25)+1.4,a,1.6)
            drop(x,y,w*rng.uniform(1,1.9)+2,a,1.5)
        for _ in range(n): # flying droplets: small ones are many and go further
            a=aim+rng.normal(0,spread*1.25); s=rng.pareto(1.9)*2.2+1.5; s=min(s,R*.16); q=R*(.35+rng.exponential(.85)); drop(cx+math.cos(a)*q,cy+math.sin(a)*q,s,a,1+rng.exponential(.45)*min(1,q/R*.5)*(s<9))
    M=N
    for cx,cy,R,n in [(.05,.80,215,520),(.97,.63,190,460),(.13,.10,135,300),(.86,.03,150,340),(.60,1.0,120,260),(-.01,.42,95,200)]:
        splat(cx*M,cy*M,R,math.atan2(.5-cy,.5-cx)+rng.normal(0,.35),.62,n)
    for _ in range(900): 
        a=rng.uniform(0,6.28); q=N*(.36+.34*rng.random()**.6); drop(N/2+math.cos(a)*q,N/2+math.sin(a)*q,rng.pareto(2.6)*1.6+1.3)
    # Drips: start where blood is thick and run down (y up in these maps), wandering, leaving a thin trail and a fat bead.
    F2=F.copy(); cand=np.argwhere(blur((F>.9).astype(np.float32),14)>.72); 
    for i in rng.permutation(len(cand))[:34]:
        y,x=cand[i]; x=float(x);y=float(y); L=rng.uniform(110,620); w=rng.uniform(4,10.5); v=0; m=int(L/3)
        for j in range(m): v=v*.93+rng.normal(0,.11); x+=v; y-=3; drop(x,y,w*(.62+.2*math.sin(j*.07+i))*(1-.25*j/m))
        drop(x,y-2,w*1.35); drop(x,y+w*.8,w*1.1)
    F[:]=F+blur(fbm(N,1.1,40)*.07,1)
    m=ss(.42,.60,F); d=(blur(m,3)*.35+blur(m,9)*.35+blur(m,26)*.5)*m; dome=np.sqrt(np.clip(blur(m,2.5)*2-1,0,1))
    pool=fbm(N,1.5,6)*.10+fbm(N,1.1,50)*.03; thick=np.clip(d*(.8+pool)+.12*dome*m,0,1); rim=m*(1-ss(.0,.8,blur(m,3.2)*2-1)); thick=np.clip(thick+rim*.22,0,1)*m
    h=blur(dome*.5+blur(m,9)*m*.9+pool*m*.6,1.3); nx,ny=normal(h,7.); save('QSOvBlood',[nx,ny,thick,m])

def lens():
    # dust film wiped by a glove, caked dirt at the rim, specks
    e=np.clip(np.maximum(abs(xx-.5),abs(yy-.5))*.9+np.hypot(xx-.5,yy-.5)*.75,0,2); cloud=fbm(N,1.45,2); fine=fbm(N,.85,30)
    wipe=np.zeros((N,N),np.float32)
    for _ in range(5):
        cx,cy=rng.uniform(-.2,1.2),rng.uniform(-1.1,-.3); r=np.hypot(xx-cx,yy-cy); R=rng.uniform(.9,1.6); W=rng.uniform(.07,.13); prof=np.interp(r,np.linspace(0,3,9000),blur(np.tile(rng.standard_normal(9000),(1,1)).repeat(1,0),0)[0] if False else np.convolve(rng.standard_normal(9000),np.ones(5)/5,'same'))
        wipe=np.maximum(wipe,ss(W,W*.45,abs(r-R+cloud*.006))*(.75+.35*prof))
    dust=np.clip(ss(.35,1.0,e)*.62+cloud*.10*ss(.2,.8,e)+fine*.035,0,1)*(1-.72*np.clip(wipe,0,1))
    cake=ss(.0,.55,e*1.55-1.02+cloud*.16+fine*.07); sp=np.zeros((N,N),np.float32)
    for _ in range(2600):
        a=rng.uniform(0,6.28); q=N*.74*rng.random()**.42; x,y=N/2+math.cos(a)*q,N/2+math.sin(a)*q; r=min(rng.pareto(2.1)*1.3+.9,13); b=rng.uniform(0,3.1); l=r*rng.uniform(0,1.3)
        seg(sp,x,y,x+math.cos(b)*l,y+math.sin(b)*l,r,r*rng.uniform(.4,1),rng.uniform(.35,1),rng.uniform(.35,1),soft=.8)
    sp*=np.clip(.75+fine*.3,0,1); R=np.clip(dust+cake*.75,0,1); R=np.maximum(R,sp*.95)
    S=np.zeros((N,N),np.float32)
    for k in range(250):
        x,y=rng.uniform(0,N,2); a=rng.normal(.5,.5) if k%3 else rng.uniform(0,6.28); L=rng.exponential(190)+30; c=rng.normal(0,.0012); m=int(L/14)+1; h=rng.uniform(.12,.55) if k%14 else .95; w=.35 if k%14 else 1.0
        for i in range(m):
            X=x+math.cos(a)*14; Y=y+math.sin(a)*14; a+=c*14; 
            if rng.random()>.07: seg(S,x,y,X,Y,w,w,h*math.sin(math.pi*(i+.4)/(m+.4)),h*math.sin(math.pi*(i+1)/(m+.6)),soft=.75)
            x,y=X,Y
    # A hit in the glass: long cracks that kink and fork, short bridges between them
    K=np.zeros((N,N),np.float32); cx,cy=N*.845,N*.80; rays=[]
    for k in range(17):
        a=k/17*6.283+rng.normal(0,.09); x,y=cx+math.cos(a)*9,cy+math.sin(a)*9; L=rng.choice([120,190,300,560],p=[.3,.3,.25,.15])*rng.uniform(.8,1.3); pts=[(x,y)]; q=0
        while q<L:
            st=rng.uniform(9,34); a+=rng.normal(0,.085); X,Y=x+math.cos(a)*st,y+math.sin(a)*st; h=1-.8*q/L; seg(K,x,y,X,Y,1.5*h+.3,1.5*h+.2,h,h*.95,soft=.8)
            if rng.random()<.16: 
                b=a+rng.choice([-1,1])*rng.uniform(.35,.8); l=rng.uniform(20,110); seg(K,X,Y,X+math.cos(b)*l,Y+math.sin(b)*l,.8*h,.2,h*.8,.1,soft=.8)
            x,y=X,Y; q+=st; pts.append((x,y))
        rays.append(pts)
    for R0 in (20,38,64,104,160):
        for k in range(17):
            if rng.random()<(.9 if R0<50 else .55):
                def at(p): 
                    t=R0*rng.uniform(.86,1.14)
                    for X,Y in p:
                        if math.hypot(X-cx,Y-cy)>=t: return X,Y
                p,q=at(rays[k]),at(rays[(k+1)%17])
                if p and q: seg(K,*p,*q,.9,.7,.8,.6,soft=.8)
    for _ in range(90): a=rng.uniform(0,6.28); q=rng.exponential(13); x,y=cx+math.cos(a)*q,cy+math.sin(a)*q; b=rng.uniform(0,6.28); l=rng.uniform(3,11); seg(K,x,y,x+math.cos(b)*l,y+math.sin(b)*l,1.6,.4,.9,.5,soft=.8)
    # Blood vessels: thick at the rim, forking and getting thinner towards the middle
    V=np.zeros((N,N),np.float32)
    def vein(x,y,a,w,L,lv):
        st=8; v=0
        for i in range(int(L/st)):
            v=v*.86+rng.normal(0,.055); a+=v*.5; to=math.atan2(N/2-y,N/2-x); a+=math.sin(to-a)*.018; X,Y=x+math.cos(a)*st,y+math.sin(a)*st; w2=w*(1-.9*st/L); h=min(1,.28+w*.11); seg(V,x,y,X,Y,w,w2,h,h,soft=1.2); x,y,w=X,Y,w2
            if lv<4 and w>.5 and rng.random()<.055: s=rng.choice([-1,1]); vein(x,y,a+s*rng.uniform(.45,.95),w*rng.uniform(.5,.75),(L-i*st)*rng.uniform(.45,.8),lv+1); a-=s*.16
            if math.hypot(x-N/2,y-N/2)<N*.17: return
    for k in range(30): a=k/30*6.283+rng.normal(0,.08); q=N*.5/max(abs(math.cos(a)),abs(math.sin(a)))+30; vein(N/2+math.cos(a)*q,N/2+math.sin(a)*q,a+math.pi+rng.normal(0,.35),rng.uniform(3,7.5),rng.uniform(420,820),0)
    V=np.clip(V+blur(V,5)*.5,0,1); save('QSOvLens',[R,S,K,V])

def tile():
    n=512
    # Real caustics: bend light through a wavy surface and count where it lands.
    h=np.zeros((n,n)); Y,X=np.mgrid[0:n,0:n]/n*2*math.pi
    for _ in range(150):
        kx,ky=rng.integers(-15,16,2); k=math.hypot(kx,ky)
        if 3.5<k<15.5: h+=np.cos(kx*X+ky*Y+rng.uniform(0,6.28))*k**-1.9
    h/=h.std(); gx=np.roll(h,-1,1)-np.roll(h,1,1); gy=np.roll(h,-1,0)-np.roll(h,1,0); acc=np.zeros((n,n)); J,I=np.mgrid[0:n,0:n]
    for _ in range(90):
        ox,oy=rng.uniform(-.5,.5,(2,n,n)); dep=88; px=(I+ox+gx*dep)%n; py=(J+oy+gy*dep)%n; np.add.at(acc,(py.astype(int)%n,px.astype(int)%n),1)
    c=blur(acc/90,.75); c=np.clip(c/np.percentile(c,99.3),0,1)**.8
    # Film dirt: hairs, fibres and specks (wraps round)
    D=np.zeros((n*3,n*3),np.float32)
    def w(x0,y0,x1,y1,a,b,h): 
        for ox in (0,n,2*n): 
            for oy in (0,n,2*n): seg(D,x0+ox,y0+oy,x1+ox,y1+oy,a,b,h,h,soft=.7)
    for _ in range(9):
        x,y=rng.uniform(0,n,2); a=rng.uniform(0,6.28); c1=rng.normal(0,.09); h0=rng.uniform(.6,1)
        for i in range(int(rng.uniform(10,34))): c1=c1*.96+rng.normal(0,.035); a+=c1; X,Y=x+math.cos(a)*3.2,y+math.sin(a)*3.2; w(x,y,X,Y,.55,.55,h0); x,y=X,Y
    for _ in range(80): x,y=rng.uniform(0,n,2); a=rng.uniform(0,6.28); r=min(rng.pareto(2)*.7+.4,4.5); l=r*rng.uniform(0,2); w(x,y,x+math.cos(a)*l,y+math.sin(a)*l,r,r*.5,rng.uniform(.4,1))
    D=D[n:2*n,n:2*n]
    # Grain with the clumpy look of silver crystals, not white noise
    g=blur(rng.standard_normal((n,n)),.85); g=g-blur(g,3.2); g=.5+g/g.std()*.16
    P=np.zeros((n,n),np.float32) # floating specks, some out of focus
    for _ in range(60):
        x,y=rng.uniform(0,n,2); r=rng.choice([1.6,2.5,5,9],p=[.45,.3,.17,.08])*rng.uniform(.8,1.2); dx=(I-x+n/2)%n-n/2; dy=(J-y+n/2)%n-n/2; d=np.sqrt(dx*dx+dy*dy)/r; P=np.maximum(P,ss(1.15,.8,d)*(.55+.45*np.clip(d,0,1)**4)*min(1,2.6/r)*rng.uniform(.5,1))
    save('QSOvTile',[c,D,g,P])
for f in (sys.argv[2].split(',') if len(sys.argv)>2 else ['frost','blood','lens','tile']): globals()[f]()

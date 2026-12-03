// DCSNavLink -> calculator bridge. The app calls window.navlink({type, wind:{fromDeg,kts}, qnhHpa}) with the
// aircraft flown in DCS and the mission weather. Something is only applied when it changes, so the pilot's own
// choice of aircraft and typed values stay until DCS reports something new.
{
// DCS unit type -> calculator aircraft id
const TYPES={
 "FA-18C_hornet":"fa18c","F-14BU":"f14bu","F-14B":"f14b","F-14A-135-GR":"f14a","F-14A-135-GR-Early":"f14a","F-14A-95-GR":"f14a",
 "AV8BNA":"av8b","Su-33":"su33","F4U-1D":"f4u","F4U-1D_CW":"f4u","F-16C_50":"f16c","F-15ESE":"f15e","F-15C":"f15c","F-4E-45MC":"f4e",
 "A-10C_2":"a10c2","A-10C":"a10c","A-10A":"a10a","F-5E-3":"f5e","F-5E-3_FC":"f5e","F-86F Sabre":"f86f","F-86F_FC":"f86f","F-100D":"f100",
 "C-130J-30":"c130","M-2000C":"m2000","Mirage-F1CE":"mf1","Mirage-F1EE":"mf1","Mirage-F1BE":"mf1","JF-17":"jf17","AJS37":"ajs37",
 "MiG-21Bis":"mig21","MiG-19P":"mig19","MiG-15bis":"mig15","MiG-15bis_FC":"mig15","MiG-29 Fulcrum":"mig29ff","MiG-29A":"mig29",
 "MiG-29S":"mig29","MiG-29G":"mig29","Su-27":"su27","J-11A":"j11","Su-25":"su25","Su-25T":"su25t","L-39C":"l39","L-39ZA":"l39",
 "C-101CC":"c101","C-101EB":"c101","MB-339A":"mb339","MB-339APAN":"mb339","Hawk":"hawk","Yak-52":"yak52","Christen Eagle II":"ce2",
 "P-51D":"p51","P-51D-30-NA":"p51","TF-51D":"p51","P-47D-30":"p47","P-47D-30bl1":"p47","P-47D-40":"p47","SpitfireLFMkIX":"spit",
 "SpitfireLFMkIXCW":"spit","MosquitoFBMkVI":"mosq","Bf-109K-4":"bf109","FW-190A8":"fw190a","FW-190D9":"fw190d","I-16":"i16",
 "La-7":"la7","AH-64D_BLK_II":"ah64","UH-1H":"uh1","OH58D":"oh58","CH-47Fbl1":"ch47","Ka-50":"ka50","Ka-50_3":"ka50","Mi-8MT":"mi8",
 "Mi-24P":"mi24","SA342M":"sa342","SA342L":"sa342","SA342Mistral":"sa342","SA342Minigun":"sa342"};

let lastWeather=null;
const set=(id,v)=>{const e=document.getElementById(id);if(e&&typeof v=="number"&&isFinite(v))e.value=Math.round(v)};

// While DCS reports an aircraft the calculator knows, that is the aircraft: the pull-down is replaced by its name.
// Without one (not connected, not in a cockpit, unknown module) the pull-down is there for planning by hand.
function lock(id){
  const sel=document.getElementById("ac");
  let name=document.getElementById("ac-dcs");
  if(!name){name=document.createElement("div");name.id="ac-dcs";
    name.style.cssText="flex:1;font-weight:650;font-size:18px;min-height:46px;display:flex;align-items:center;gap:8px;flex-wrap:wrap";
    sel.parentNode.insertBefore(name,sel)}
  if(id){
    if(sel.value!==id)window.dcsCalc.select(id); // only on a change: selecting resets the aircraft's fields
    name.innerHTML="";name.append(sel.options[sel.selectedIndex].text);
    const tag=document.createElement("span");tag.className="lbl";tag.textContent="from DCS";name.append(tag);
  }
  sel.hidden=!!id;name.style.display=id?"flex":"none";
}

window.navlink=function(info){
  let changed=false;
  const flown=info.type?TYPES[info.type]:undefined;
  if(flown&&document.getElementById("ac").value!==flown)changed=true;
  lock(flown);
  const weather=JSON.stringify([info.wind||null,info.qnhHpa??null]);
  if(weather!==lastWeather){lastWeather=weather;
    if(info.wind){for(const id of["w-wd","r-wd"])set(id,info.wind.fromDeg);for(const id of["w-ws","r-ws"])set(id,info.wind.kts)}
    set("q-qnh",info.qnhHpa);changed=true}
  if(changed)window.dcsCalc.calc();
};
window.navlinkTypes=TYPES;

// ---------- "Fill from DCS": one snapshot of the aircraft, plus the waypoint chosen in the app ----------
const KG=0.45359237,KT=1.943844,FT=3.28084,NM=3440.065; // NM = earth radius in nautical miles
const has=v=>typeof v=="number"&&isFinite(v);
const rad=a=>a*Math.PI/180,deg=r=>r*180/Math.PI,norm=a=>((a%360)+360)%360;

function leg(a,b){ // great-circle distance (nm) and true bearing from a to b
  const p1=rad(a.lat),p2=rad(b.lat),dl=rad(b.lon-a.lon);
  const h=Math.sin((p2-p1)/2)**2+Math.cos(p1)*Math.cos(p2)*Math.sin(dl/2)**2;
  return{nm:2*NM*Math.asin(Math.sqrt(h)),brg:norm(deg(Math.atan2(Math.sin(dl)*Math.cos(p2),Math.cos(p1)*Math.sin(p2)-Math.sin(p1)*Math.cos(p2)*Math.cos(dl))))};
}

// state: the PC's snapshot (SI units); wp: {name,lat,lon,elevM?} or null. onlyLeg: a different waypoint was picked,
// so only the distance-dependent fields change and edits made since the fill stay. Returns a short report.
window.navlinkFill=function(state,wp,onlyLeg){
  const C=window.dcsCalc,filled=[],missing=[];
  const put=(id,v,dec=0)=>{const e=document.getElementById(id);if(e&&has(v))e.value=dec?v.toFixed(dec):String(Math.round(v))};
  const id=TYPES[state.type];
  if(!id)return "The calculator has no data for "+state.type+".";
  const wind=has(state.windN)&&has(state.windE);
  if(!onlyLeg){
  lock(id);
  filled.push("aircraft");
  const weight=kg=>C.unit()=="kg"?kg:kg/KG;

  if(state.stations){
    const d=C.stores(),map={},unknown=[];
    for(const s of state.stations){
      if(!(s.count>0)||!s.clsid)continue;
      const st=d.st.find(x=>x[0]===s.n),match=i=>d.stores[i][2]&&d.stores[i][2].includes(s.clsid);
      let i=st?st[1].find(match):undefined;
      if(i===undefined){const j=d.stores.findIndex((x,j)=>match(j));if(j>=0)i=j}
      if(i===undefined)unknown.push(s.n);else map[s.n]=i;
    }
    C.loadout(map);filled.push("loadout ("+Object.keys(map).length+" stations)");
    if(unknown.length)missing.push("unknown store on station "+unknown.join(", "));
  }else missing.push("loadout");

  // module fuel exports are not all trustworthy: refuse values that cannot be kilograms for this aircraft
  // Some modules (A-10C II) report internal fuel as a fraction of full instead of kilograms.
  const capKg=C.current().fuel*KG,raw=state.fuelIntKg,fraction=has(raw)&&raw>0&&raw<=1.5,int=fraction?raw*capKg:raw;
  let ext=has(state.fuelExtKg)&&state.fuelExtKg>0?state.fuelExtKg:0;
  if(fraction&&ext&&ext<=1.5){ext=0;missing.push("external tank fuel (unknown unit for this module)")}
  if(has(int)&&int>0&&int<=capKg*1.15){
    put("to-fuel",weight(int));for(const f of["l-fuel","b-now","f-now"])put(f,weight(int+ext));filled.push("fuel");
  }else missing.push("fuel");

  const gs=has(state.velN)&&has(state.velE)?Math.hypot(state.velN,state.velE)*KT:NaN,flying=gs>50;
  if(has(state.altM)){put("d-alt",state.altM*FT);put("s-alt",state.altM*FT)}
  if(flying){
    for(const f of["d-gs","t-gs","f-gs"])put(f,gs);
    if(has(state.iasMs))put("s-ias",state.iasMs*KT);
    if(has(state.tasMs))put("r-tas",state.tasMs*KT);
    if(!fraction&&state.flowKgS>0.001)put("f-ff",weight(state.flowKgS*3600));else missing.push("fuel flow (planning value kept)");
    filled.push("speed");
  }else missing.push("speed and fuel flow (not airborne: planning values kept)");

  if(wind){put("r-wd",norm(deg(Math.atan2(-state.windE,-state.windN))));put("r-ws",Math.hypot(state.windN,state.windE)*KT);filled.push("wind")}
  if(has(state.timeS)){const t=Math.floor(state.timeS);document.getElementById("t-now").value=[t/3600,t%3600/60,t%60].map(x=>String(Math.floor(x)).padStart(2,"0")).join(":");filled.push("mission time")}
  }

  let to="";
  if(wp&&has(state.lat)&&has(state.lon)){
    const l=leg(state,wp),head=wind?-(state.windN*Math.cos(rad(l.brg))+state.windE*Math.sin(rad(l.brg)))*KT:0;
    for(const f of["b-dist","f-dist","t-dist"])put(f,l.nm,1);
    put("b-hw",head);
    if(has(wp.elevM)){const elev=wp.elevM*FT;put("q-elev",elev);put("d-tgt",Math.round((elev+1000)/100)*100)}
    to=wp.name+": "+l.nm.toFixed(0)+" nm, bearing "+String(Math.round(l.brg)%360).padStart(3,"0")+"° true.\n";
  }else if(wp)missing.push("distance (no position)");
  else missing.push("distance (choose a waypoint)");
  C.refresh();
  return to+(filled.length?"Filled: "+filled.join(", ")+".":"")+(missing.length?"\nNot filled: "+missing.join("; ")+".":"");
};
}

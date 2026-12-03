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

let lastType=null,lastWeather=null;
const set=(id,v)=>{const e=document.getElementById(id);if(e&&typeof v=="number"&&isFinite(v))e.value=Math.round(v)};

window.navlink=function(info){
  let changed=false;
  if(info.type&&info.type!==lastType){lastType=info.type;const id=TYPES[info.type];if(id){window.dcsCalc.select(id);changed=true}}
  const weather=JSON.stringify([info.wind||null,info.qnhHpa??null]);
  if(weather!==lastWeather){lastWeather=weather;
    if(info.wind){for(const id of["w-wd","r-wd"])set(id,info.wind.fromDeg);for(const id of["w-ws","r-ws"])set(id,info.wind.kts)}
    set("q-qnh",info.qnhHpa);changed=true}
  if(changed)window.dcsCalc.calc();
};
window.navlinkTypes=TYPES;
}

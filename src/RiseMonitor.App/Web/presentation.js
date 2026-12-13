/* View-only estimates. Raw sensor readings and diagnostic data are never changed. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;else root.DiviiaModel=api;})(globalThis,function(){
'use strict';
const valid=x=>typeof x==='number'&&Number.isFinite(x)&&x>=0;
const live=x=>x&&x.state==='ok'&&valid(x.value)&&x.kind!=='Specification'&&x.kind!=='Estimated';
const defaults={cpu:65,gpu:75,ram:3,motherboard:25,ssd:3,hdd:7,disk:5};
const key=d=>d.id+'|'+d.name;
const sensors=d=>d.sensors||[];
function ramFrequency(d){
 const configured=d.properties?.['Çalışma hızı'];
 const match=/^(\d+(?:\.\d+)?) MT\/s$/.exec(configured||'');
 return {key:'frequency',label:'Frekans',value:match?Number(match[1]):null,unit:'MT/s',kind:'Specification',source:'Windows / SMBIOS yapılandırılmış bellek aktarım hızı'};
}
function knownPower(d){
 if(d.category==='cpu'||d.category==='gpu')return (d.metrics||[]).find(m=>m.key==='power'&&live(m)&&m.unit==='W')||null;
 const names=d.category==='ram'?['Memory Power','DRAM','Memory','Total Power']:d.category==='motherboard'?['Motherboard Power','Board Power','Motherboard','Total Power']:['Drive Power','Device Power','Total Power','Power'];
 for(const name of names){
  const found=sensors(d).filter(s=>s.type==='Power'&&s.unit==='W'&&s.name===name);
  if(found.length>1)return null;
  if(found.length===1)return live(found[0])?{...found[0],sensorId:found[0].id,source:found[0].provider+' · '+found[0].name}:null;
 }
 return null;
}
function integrated(d){return d.id.startsWith('/gpu-intel-integrated/')||d.properties?.['PowerIncludedInCpu']==='true'||/^(AMD )?Radeon(\(TM\)| \(TM\))? Graphics$/i.test(d.name);}
function estimate(d){
 const p=d.properties||{};
 if(d.category==='ram'){
  const modules=Number(p['Modül sayısı']);
  const count=Number.isInteger(modules)&&modules>0?modules:Math.max(1,Object.keys(p).filter(k=>/^RAM \d+$/.test(k)).length);
  return {value:defaults.ram*count,source:'Düzenlenebilir varsayım: modül başına 3 W; bu RAM modelinin ölçümü değildir.'};
 }
 if(d.category==='disk'){
  // Manufacturer typical idle/operating values, not SMART power telemetry.
  if(/^ST2000DM006(?:-|$)/i.test(d.name)){
   if(sensors(d).some(s=>s.state==='sleeping'))return {value:.75,source:'Seagate ST2000DM006 veri sayfası: uyku tipik 0,75 W; tahmin.'};
   const activity=(d.metrics||[]).find(m=>m.key==='usage'&&live(m));
   const fraction=activity?Math.min(1,activity.value/100):.5;
   return {value:5.4+(8-5.4)*fraction,source:'Seagate ST2000DM006: boşta 5,4 W, çalışırken tipik 8 W. Etkinliğe göre doğrusal tahmin; watt sensörü değildir.'};
  }
  const type=p['Disk türü']==='SSD'||d.id.startsWith('/nvme/')?'ssd':p['Disk türü']==='HDD'?'hdd':'disk';
  return {value:defaults[type],source:'Düzenlenebilir '+type.toUpperCase()+' varsayımı; bu disk modelinin ölçümü değildir.'};
 }
 return {value:defaults[d.category],source:'Düzenlenebilir genel '+d.category+' varsayımı; modelin güç ölçümü veya TDP değeri değildir.'};
}
function power(data,overrides={}){
 const available=['live','partial'].includes(data.state),all=data.devices||[],used=new Set(),components=[];
 for(const d of all.filter(d=>['cpu','gpu','ram','motherboard','disk'].includes(d.category))){
  if(components.some(c=>c.id===d.id))continue;
  const shared=d.category==='gpu'&&integrated(d)&&all.some(x=>x.category==='cpu');
  let measurement=knownPower(d);
  const duplicate=measurement?.sensorId&&used.has(measurement.sensorId);
  if(measurement?.sensorId)used.add(measurement.sensorId);
  const assumed=estimate(d),setting=overrides[key(d)],custom=valid(setting)&&setting<=5000;
  components.push({id:d.id,name:d.name,category:d.category,settingKey:key(d),value:available?(measurement?.value??(custom?setting:assumed.value)):null,
   kind:measurement?'Measured':'Estimated',included:!shared&&!duplicate,reason:shared?'CPU paketinde · toplama eklenmez':duplicate?'Ortak güç kaynağı · toplama eklenmez':null,source:measurement?.source||(custom?'Kullanıcının belirlediği watt varsayımı.':assumed.source),
   sensorId:measurement?.sensorId||null,defaultWatts:assumed.value});
 }
 const included=components.filter(c=>c.included),complete=available&&included.length>0&&included.every(c=>valid(c.value));
 const total=complete?included.reduce((sum,c)=>sum+c.value,0):null;
 const estimated=included.some(c=>c.kind==='Estimated');
 const psus=all.filter(d=>d.category==='psu'&&d.id!=='no-psu-sensor');
 function psuTotal(metricKey){
  const readings=psus.map(d=>(d.metrics||[]).find(m=>m.key===metricKey&&m.unit==='W'&&m.sensorId&&live(m)));
  if(!available||!readings.length||readings.some(r=>!r)||new Set(readings.map(r=>r.sensorId)).size!==readings.length)return null;
  return readings.reduce((sum,r)=>sum+r.value,0);
 }
 const input=psuTotal('input-power'),output=psuTotal('output-power'),reported=psuTotal('reported-power');
 return {components,total,estimated,input,output,reported,main:input!==null?{value:input,label:'PSU giriş gücü',kind:'Measured'}:output!==null?{value:output,label:'PSU çıkış gücü',kind:'Measured'}:reported!==null?{value:reported,label:'PSU bildirilen güç',kind:'Measured'}:{value:total,label:'Bileşen toplamı',kind:estimated?'Estimated':'Calculated'}};
}
return {ramFrequency,power,key};
});

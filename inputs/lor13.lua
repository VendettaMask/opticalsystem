local eps = {
[565]={Titania={5.8827738164910262,7.6353259205354862e-06},Silica={2.1292763134374733,0},},
[566]={Titania={5.8795895653329895,7.5952643675132198e-06},Silica={2.1291612361076853,0},},
[567]={Titania={5.8764281917282091,7.5556217153774068e-06},Silica={2.1290467903811576,0},},
[568]={Titania={5.8732894575142058,7.5163916612000419e-06},Silica={2.1289329716028158,0},},
[569]={Titania={5.8701731278775231,7.477568024039306e-06},Silica={2.1288197751607618,0},},
[570]={Titania={5.8670789712932656,7.4391447420697349e-06},Silica={2.1287071964857907,0},},
[533]={Titania={5.9983761746782411,9.1838836191484419e-06},Silica={2.1333225895838623,0},},
[534]={Titania={5.9943102784485855,9.1261719662824534e-06},Silica={2.1331845567419374,0},},
[535]={Titania={5.9902770981643458,9.0691678478375617e-06},Silica={2.1330473305296596,0},},
[536]={Titania={5.986276246116466,9.0128588922482231e-06},Silica={2.1329109046112253,0},},
}
for _,nm in ipairs({565,566,567,568,569,570,533,534,535,536}) do
local S=S4.NewSimulation()
S:SetLattice({0.3,0},{0,0.3})
S:SetLatticeTruncation('Parallelogramic')
S:SetNumG(729)
S:AddMaterial('air',{1,0})
S:AddMaterial('Titania',eps[nm].Titania)
S:AddMaterial('Silica',eps[nm].Silica)
S:AddLayer('top',0,'air')
S:AddLayer('L0',0.6,'air')
S:SetLayerPatternCircle('L0','Titania',{0,0},0.095)
S:AddLayer('base',0.3,'Silica')
S:AddLayer('bottom',0,'air')
S:SetFrequency(1000/nm)
local function power(s,p)
  S:SetExcitationPlanewave({30,90},{s,0},{p,0})
  local inc,back=S:GetPowerFlux('top',0)
  local out=S:GetPowerFlux('bottom',0)
  return out/inc,-back/inc
end
local tx,rx=power(0,1)
local ty,ry=power(1,0)
assert(S:GetNumG()==729,'unexpected basis size')
io.write(string.format('%d,%.17g,%.17g,%.17g,%.17g\n',nm,tx,rx,ty,ry))
end

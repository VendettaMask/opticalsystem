for _,m in ipairs({5,9}) do
do
local eps = {
[572]={Titania={5.860956267271888,7.3634755753176559e-06},Silica={2.1284838743708794,0}},
[573]={Titania={5.8579272727022635,7.3262181377325102e-06},Silica={2.1283731220017277,0}},
[573.25]={Titania={5.857173357339156,7.3169629396631124e-06},Silica={2.1283455278161312,0}},
[573.5]={Titania={5.8564207684870704,7.3077312321980907e-06},Silica={2.128317971056167,0}},
[574]={Titania={5.8549195568082428,7.2893379445262618e-06},Silica={2.1282629695403115,0}},
[575]={Titania={5.8519329036466914,7.2528294890961763e-06},Silica={2.128153412623853,0}},
}
for _,nm in ipairs({573,574}) do
local S=S4.NewSimulation()
S:SetLattice({0.3,0},{0,0.3})
S:SetLatticeTruncation('Parallelogramic')
S:SetNumG((2*m+1)^2)
S:AddMaterial('air',{1,0})
S:AddMaterial('Titania',eps[nm].Titania)
S:AddMaterial('Silica',eps[nm].Silica)
S:AddLayer('top',0,'air')
S:AddLayer('L0',0.6,'air')
S:SetLayerPatternCircle('L0','Titania',{0,0},0.09)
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
assert(S:GetNumG()==(2*m+1)^2,'unexpected basis size')
io.write(string.format('%d,%.9g,%.17g,%.17g,%.17g,%.17g\n',m,nm,tx,rx,ty,ry))
end
end
do
local eps = {
[567]={Titania={5.8764281917282091,7.5556217153774068e-06},Silica={2.1290467903811576,0}},
[568]={Titania={5.8732894575142058,7.5163916612000419e-06},Silica={2.1289329716028158,0}},
[569]={Titania={5.8701731278775231,7.477568024039306e-06},Silica={2.1288197751607618,0}},
}
for _,nm in ipairs({568}) do
local S=S4.NewSimulation()
S:SetLattice({0.3,0},{0,0.3})
S:SetLatticeTruncation('Parallelogramic')
S:SetNumG((2*m+1)^2)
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
assert(S:GetNumG()==(2*m+1)^2,'unexpected basis size')
io.write(string.format('%d,%.9g,%.17g,%.17g,%.17g,%.17g\n',m,nm,tx,rx,ty,ry))
end
end
end

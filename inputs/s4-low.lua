for _,m in ipairs({5,9}) do
do
local eps = {
[573]={Titania={5.858065813318982,9.796681802730991E-08},Silica={2.1286637653522242,0}},
[574]={Titania={5.855090140817394,9.427071980173043E-08},Silica={2.1285540793050295,0}},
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
[568]={Titania={5.87337989061518,1.2084374955071206E-07},Silica={2.1292201407465603,0}},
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

local eps = {
[572.5]={Titania={5.8594390965393952,7.34479935270698e-06},Silica={2.1284284229235917,0}},
[572.75]={Titania={5.8586825179679209,7.3354969130585067e-06},Silica={2.1284007536813609,0}},
[573.25]={Titania={5.857173357339156,7.3169629396631124e-06},Silica={2.1283455278161312,0}},
[573.5]={Titania={5.8564207684870704,7.3077312321980907e-06},Silica={2.128317971056167,0}},
[573.75]={Titania={5.8556695027661672,7.2985229290965018e-06},Silica={2.1282904516535908,0}},
[574.25]={Titania={5.8541709272566811,7.2801761930618179e-06},Silica={2.1282355246483977,0}},
}
for _,nm in ipairs({572.5,572.75,573.25,573.5,573.75,574.25}) do
local S=S4.NewSimulation()
S:SetLattice({0.3,0},{0,0.3})
S:SetLatticeTruncation('Parallelogramic')
S:SetNumG(729)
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
assert(S:GetNumG()==729,'unexpected basis size')
io.write(string.format('%.9g,%.17g,%.17g,%.17g,%.17g\n',nm,tx,rx,ty,ry))
end

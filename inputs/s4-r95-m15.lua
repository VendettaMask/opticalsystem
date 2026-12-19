local eps = {
[567]={Titania={5.8764281917282091,7.5556217153774068e-06},Silica={2.1290467903811576,0}},
[568]={Titania={5.8732894575142058,7.5163916612000419e-06},Silica={2.1289329716028158,0}},
[569]={Titania={5.8701731278775231,7.477568024039306e-06},Silica={2.1288197751607618,0}},
}
for _,nm in ipairs({567,568,569}) do
local S=S4.NewSimulation()
S:SetLattice({0.3,0},{0,0.3})
S:SetLatticeTruncation('Parallelogramic')
S:SetNumG(961)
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
assert(S:GetNumG()==961,'unexpected basis size')
io.write(string.format('%.9g,%.17g,%.17g,%.17g,%.17g\n',nm,tx,rx,ty,ry))
end

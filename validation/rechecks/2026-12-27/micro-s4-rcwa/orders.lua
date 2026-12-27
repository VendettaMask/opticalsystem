-- Same isotropic materials and air normalization as the RCWA application.
-- SetLayerPatternRectangle and GetPowerFluxByOrder as in S4's
-- examples/1d/Bi_OE_18_11969_2010/fig3a.lua.
io.write('cell,pol,m,n,T,R\n')
for _,cell in ipairs({'ridge','posts','cutoff'}) do
    local S=S4.NewSimulation()
    local ridge,cut = cell=='ridge',cell=='cutoff'
    if ridge then S:SetLattice(0.8)
    elseif cut then S:SetLattice({320,0},{0,320})
    else S:SetLattice({0.8,0},{0,0.66}) end
    S:SetLatticeTruncation('Parallelogramic')
    S:SetNumG(ridge and 11 or cut and 121 or 49)
    S:AddMaterial('air',{1,0})
    S:AddMaterial('glass',cut and {2.141838615060806,0} or {2.1285540793050295,0})
    S:AddMaterial('post',cut and {4.28011079167259,0} or {5.855090140817394,9.427071980173043E-08})
    S:AddLayer('top',0,'air')
    if cut then
        S:AddLayer('upper',360,'air')
        S:SetLayerPatternRectangle('upper','post',{0,0},0,{80,80})
    else
        S:AddLayer('upper',0.09,'air')
        S:SetLayerPatternRectangle('upper','post',{0,0},0,{0.18,ridge and 0 or 0.12})
        S:AddLayer('lower',0.13,'air')
        if ridge then S:SetLayerPatternRectangle('lower','glass',{0.105,0},0,{0.115,0})
        else S:SetLayerPatternCircle('lower','glass',{0.105,-0.07},0.115) end
    end
    S:AddLayer('base',cut and 300 or 0.3,'glass')
    S:AddLayer('bottom',0,'air')
    S:UseDiscretizedEpsilon(false)
    S:SetFrequency(cut and 1/480 or 1000/574)
    for _,pol in ipairs({'p','s'}) do
        S:SetExcitationPlanewave(cut and {30,90} or {22,31},{pol=='s' and 1 or 0,0},{pol=='p' and 1 or 0,0})
        local inc=S:GetPowerFlux('top',0)
        local G=S:GetGList()
        local r=S:GetPowerFluxByOrder('top',0)
        local t=S:GetPowerFluxByOrder('bottom',0)
        for i,g in ipairs(G) do
            if t[i][1]/inc > 1e-8 then
                io.write(string.format('%s,%s,%d,%d,%.17g,%.17g\n',cell,pol,g[1],g[2],t[i][1]/inc,-r[i][2]/inc))
            end
        end
    end
end

using Godot;

namespace Megablock;

public partial class ZoneEditor : Control
{
    private readonly string _directory;
    private readonly List<SavedZone> _saved = new();
    private ZoneDesign _design = ZoneDesign.Residential();
    private ZonePreview _view = null!;
    private OptionButton _use = null!;
    private SpinBox _floors = null!;
    private SpinBox _lotWidth = null!;
    private SpinBox _lotDepth = null!;
    private SpinBox _coverage = null!;
    private SpinBox _front = null!;
    private SpinBox _back = null!;
    private SpinBox _side = null!;
    private SpinBox _households = null!;
    private SpinBox _people = null!;
    private SpinBox _living = null!;
    private SpinBox _parking = null!;
    private SpinBox _garage = null!;
    private HSlider _income = null!;
    private HSlider _construction = null!;
    private HSlider _material = null!;
    private HSlider _land = null!;
    private HSlider _laborHours = null!;
    private HSlider _additional = null!;
    private HSlider _down = null!;
    private HSlider _mortgage = null!;
    private HSlider _inflation = null!;
    private Label _incomeValue = null!;
    private Label _constructionValue = null!;
    private Label _materialValue = null!;
    private Label _landValue = null!;
    private Label _laborHoursValue = null!;
    private Label _additionalValue = null!;
    private Label _downValue = null!;
    private Label _mortgageValue = null!;
    private Label _inflationValue = null!;
    private LineEdit _name = null!;
    private GridContainer _grid = null!;
    private Label _readout = null!;
    private Label _wall = null!;
    private Label _footprint = null!;
    private Label _gross = null!;
    private Label _floor = null!;
    private Label _livableFloor = null!;
    private Label _free = null!;
    private Label _lot = null!;
    private Label _density = null!;
    private Label _costLand = null!;
    private Label _costLandDetail = null!;
    private Label _costMaterials = null!;
    private Label _costMaterialsDetail = null!;
    private Label _costLabor = null!;
    private Label _costLaborDetail = null!;
    private Label _costBuilding = null!;
    private Label _costBuildingDetail = null!;
    private Label _costAdditional = null!;
    private Label _costAdditionalDetail = null!;
    private Label _costTotal = null!;
    private Label _costDown = null!;
    private Label _costDownDetail = null!;
    private Label _costLoan = null!;
    private Label _costLoanDetail = null!;
    private Label _costMonthly = null!;
    private Label _costMonthlyDetail = null!;
    private Label _costAnnual = null!;
    private Label _costAnnualDetail = null!;
    private Label _costReal = null!;
    private Label _costRealDetail = null!;
    private Label _costDebt = null!;
    private Label _costDebtDetail = null!;
    private Label _note = null!;
    private int _selected = -1;
    private bool _loading;

    public ZoneEditor(string dataDirectory)
    {
        _directory = Path.Combine(dataDirectory, "zones");
    }

    public override void _Ready()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var root = new HBoxContainer();
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        root.AddThemeConstantOverride("separation", 10);
        AddChild(root);
        root.AddChild(BuildMeasures());

        var left = new VBoxContainer();
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        left.SizeFlagsVertical = SizeFlags.ExpandFill;
        left.SizeFlagsStretchRatio = 1.4f;
        left.AddThemeConstantOverride("separation", 10);
        root.AddChild(left);

        var previewWrap = new PanelContainer();
        previewWrap.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        previewWrap.SizeFlagsVertical = SizeFlags.ExpandFill;
        previewWrap.SizeFlagsStretchRatio = 1.3f;
        previewWrap.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        left.AddChild(previewWrap);

        _view = new ZonePreview { Design = _design };
        _view.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _view.SizeFlagsVertical = SizeFlags.ExpandFill;
        previewWrap.AddChild(_view);
        left.AddChild(BuildCosts());

        var rightWrap = new PanelContainer
        {
            CustomMinimumSize = new Vector2(420, 0),
        };
        rightWrap.SizeFlagsVertical = SizeFlags.ExpandFill;
        rightWrap.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        root.AddChild(rightWrap);

        var right = new VBoxContainer();
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        right.AddThemeConstantOverride("separation", 10);
        rightWrap.AddChild(right);
        right.AddChild(UiKit.Body("The lot sits beside the road."));

        _use = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _use.AddItem("Residential", (int)BuildingUse.Residential);
        _use.Select(0);
        right.AddChild(Field("Use", _use));

        _households = Spin(1, 400, _design.Households, 1, true);
        _people = Spin(0.1, 20, _design.PeoplePerHousehold, 0.1, false);
        _living = Spin(1, 200, _design.LivingSpacePerPersonM2, 1, true);
        _living.Suffix = " m²";
        _parking = Spin(0, 8, _design.ParkingPerHousehold, 0.1, false);
        _garage = Spin(0, 2000, _design.GarageM2, 1, true);
        _garage.Suffix = " m²";
        _garage.TooltipText = "Taken out of the livable floor area.";
        _floors = Spin(1, SimConstants.MaxBuildingFloors, _design.MaxFloors, 1, true);
        _lotWidth = Spin(6, 120, _design.LotWidthMeters, 1, true);
        _lotWidth.Suffix = " m";
        _lotDepth = Spin(6, ZoneDesign.ParcelDepthMeters, _design.LotDepthMeters, 1, true);
        _lotDepth.Suffix = " m";
        _lotDepth.TooltipText = "How deep the lot is, up to 48 m.";
        _coverage = Spin(5, 100, _design.Coverage * 100f, 5, true);
        _coverage.Suffix = " %";
        _front = SetbackSpin(_design.FrontSetbackMeters);
        _back = SetbackSpin(_design.BackSetbackMeters);
        _side = SetbackSpin(_design.SideSetbackMeters);
        right.AddChild(Field("Households", _households));
        right.AddChild(Field("People per household", _people));
        right.AddChild(Field("Living space per person", _living));
        right.AddChild(Field("Parking per household", _parking));
        right.AddChild(Field("Garage", _garage));
        right.AddChild(Field("Max floors", _floors));
        right.AddChild(Field("Lot width", _lotWidth));
        right.AddChild(Field("Lot depth", _lotDepth));
        right.AddChild(Field("Parcel coverage", _coverage));
        right.AddChild(Field("Front setback", _front));
        right.AddChild(Field("Back setback", _back));
        right.AddChild(Field("Side setback", _side));
        _households.TooltipText = "How many households live in the building.";
        _people.TooltipText = "Average number of people in one household.";
        _living.TooltipText = "Square metres of floor for one person. The ground floor is sized so every person fits when the building has its maximum number of floors. Each floor is 2.8 m tall.";
        _parking.TooltipText = "Parking spaces required for each household.";
        _coverage.TooltipText = "The most of the lot the ground floor may cover.";
        _front.TooltipText = "How far the building stays from the road.";
        _back.TooltipText = "How far the building stays from the edge opposite the road.";
        _side.TooltipText = "How far the building stays from each side of the lot.";

        _readout = UiKit.Body("", muted: true);
        right.AddChild(_readout);

        _households.ValueChanged += _ => OnEdited();
        _people.ValueChanged += _ => OnEdited();
        _living.ValueChanged += _ => OnEdited();
        _parking.ValueChanged += _ => OnEdited();
        _garage.ValueChanged += _ => OnEdited();
        _floors.ValueChanged += _ => OnEdited();
        _lotWidth.ValueChanged += _ => OnEdited();
        _lotDepth.ValueChanged += _ => OnEdited();
        _coverage.ValueChanged += _ => OnEdited();
        _front.ValueChanged += _ => OnEdited();
        _back.ValueChanged += _ => OnEdited();
        _side.ValueChanged += _ => OnEdited();
        Refresh();
        ReloadSaved(null);
    }

    private Control BuildCosts()
    {
        var panel = new PanelContainer();
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;
        panel.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        panel.AddChild(scroll);
        var box = new VBoxContainer();
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(box);
        box.AddChild(UiKit.Body("Costs"));
        _income = CostSlider(box, "Household income", 0, 500_000, 1_000, _design.HouseholdIncome, out _incomeValue);
        _material = CostSlider(box, "Materials", 0, 1_000, 1, _design.MaterialDollarsPerCubicMeter, out _materialValue);
        _construction = CostSlider(box, "Labor", 0, 200, 1, _design.ConstructionDollarsPerHour, out _constructionValue);
        _laborHours = CostSlider(box, "Labor intensity", 0, 40, 0.01, _design.LaborHoursPerSquareMeter, out _laborHoursValue);
        _land = CostSlider(box, "Land", 0, 5_000, 5, _design.LandDollarsPerSquareMeter, out _landValue);
        _additional = CostSlider(box, "Additional costs", 0, 100, 1, _design.AdditionalPercent, out _additionalValue);
        _down = CostSlider(box, "Down payment", 0, 100, 1, _design.DownPaymentPercent, out _downValue);
        _mortgage = CostSlider(box, "Mortgage rate", 0, 20, 0.01, _design.MortgagePercent, out _mortgageValue);
        _inflation = CostSlider(box, "Inflation", 0, 15, 0.1, _design.InflationPercent, out _inflationValue);
        _material.TooltipText = "Cost per cubic metre of enclosed building volume.";
        _laborHours.TooltipText = "Worker-hours per square metre of gross floor area.";
        _mortgage.TooltipText = "Nominal annual interest rate on a 30-year mortgage.";
        _inflation.TooltipText = "Annual inflation, used to state the payment in later years.";
        _income.ValueChanged += _ => OnEdited();
        _construction.ValueChanged += _ => OnEdited();
        _material.ValueChanged += _ => OnEdited();
        _laborHours.ValueChanged += _ => OnEdited();
        _land.ValueChanged += _ => OnEdited();
        _additional.ValueChanged += _ => OnEdited();
        _down.ValueChanged += _ => OnEdited();
        _mortgage.ValueChanged += _ => OnEdited();
        _inflation.ValueChanged += _ => OnEdited();
        return panel;
    }

    private static HSlider CostSlider(VBoxContainer box, string caption, double min, double max, double step, double value, out Label readout)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        var name = new Label
        {
            Text = caption,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        name.AddThemeColorOverride("font_color", UiKit.Text);
        readout = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        readout.AddThemeColorOverride("font_color", UiKit.Muted);
        row.AddChild(name);
        row.AddChild(readout);
        box.AddChild(row);
        var slider = new HSlider
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            Value = value,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 24),
        };
        box.AddChild(slider);
        return slider;
    }

    private Control BuildLibrary()
    {
        var box = new VBoxContainer();
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.SizeFlagsVertical = SizeFlags.ExpandFill;
        box.AddThemeConstantOverride("separation", 6);
        box.AddChild(UiKit.Body("Custom zones"));

        var nameRow = new HBoxContainer();
        nameRow.AddThemeConstantOverride("separation", 8);
        _name = new LineEdit
        {
            PlaceholderText = "Zone name",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 44),
        };
        _name.TextSubmitted += _ => SaveZone();
        var save = UiKit.MakeButton("Save");
        save.CustomMinimumSize = new Vector2(120, 44);
        save.AddThemeFontSizeOverride("font_size", 18);
        save.Pressed += SaveZone;
        nameRow.AddChild(_name);
        nameRow.AddChild(save);
        box.AddChild(nameRow);

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 160),
        };
        _grid = new GridContainer
        {
            Columns = 2,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _grid.AddThemeConstantOverride("h_separation", 8);
        _grid.AddThemeConstantOverride("v_separation", 8);
        scroll.AddChild(_grid);
        box.AddChild(scroll);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 8);
        var load = UiKit.MakeButton("Load");
        var delete = UiKit.MakeButton("Delete");
        load.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        delete.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        load.Pressed += () => LoadZone(_selected);
        delete.Pressed += DeleteZone;
        actions.AddChild(load);
        actions.AddChild(delete);
        box.AddChild(actions);

        _note = UiKit.Body("", muted: true);
        box.AddChild(_note);
        return box;
    }

    private void OnEdited()
    {
        if (_loading)
            return;
        _design = new ZoneDesign(
            BuildingUse.Residential,
            (int)_floors.Value,
            (float)_lotWidth.Value,
            (float)_coverage.Value / 100f,
            (float)_front.Value,
            (float)_back.Value,
            (float)_side.Value,
            (int)_households.Value,
            (float)_people.Value,
            (float)_living.Value,
            (float)_parking.Value,
            (float)_lotDepth.Value,
            (float)_income.Value,
            (float)_construction.Value,
            (float)_material.Value,
            (float)_land.Value,
            (float)_laborHours.Value,
            (float)_additional.Value,
            (float)_down.Value,
            (float)_mortgage.Value,
            (float)_inflation.Value,
            (float)_garage.Value);
        Refresh();
    }

    private void Refresh()
    {
        _view.Design = _design;
        _view.QueueRedraw();
        var house = _design.House();
        var building = _design.Building();
        var totalFloor = building.HasBuilding
            ? ZoneDesign.InhabitableFloor(building.Width, building.Depth, building.Floors)
            : 0f;
        var bill = _design.Cost();
        _wall.Text = Area(house.Wall);
        _footprint.Text = Area(house.Footprint);
        _gross.Text = Area(bill.GrossFloorArea);
        _floor.Text = Area(totalFloor);
        _livableFloor.Text = Area(house.Floor);
        _free.Text = Area(house.Free);
        _lot.Text = Area(_design.LotAreaM2);
        _density.Text = _design.LotAreaM2 <= 0f ? "—" : $"{_design.PopulationDensityPerKm2:N0} /km²";
        _incomeValue.Text = $"${_design.HouseholdIncome:#,0}";
        _materialValue.Text = $"${_design.MaterialDollarsPerCubicMeter:0}/m³";
        _constructionValue.Text = $"${_design.ConstructionDollarsPerHour:0}/h";
        _laborHoursValue.Text = $"{_design.LaborHoursPerSquareMeter:0.00} h/m²";
        _landValue.Text = $"${_design.LandDollarsPerSquareMeter:0}/m²";
        _additionalValue.Text = $"{_design.AdditionalPercent:0}%";
        _downValue.Text = $"{_design.DownPaymentPercent:0}%";
        _mortgageValue.Text = $"{_design.MortgagePercent:0.00}%";
        _inflationValue.Text = $"{_design.InflationPercent:0.0}%";
        _costMaterials.Text = Dollars(bill.Materials);
        _costMaterialsDetail.Text = $"{bill.GrossFloorArea:0.#} m² × {ZoneDesign.FloorHeightMeters:0.0} m × ${_design.MaterialDollarsPerCubicMeter:0}/m³";
        _costLabor.Text = Dollars(bill.Labor);
        _costLaborDetail.Text = $"{bill.GrossFloorArea:0.#} m² × {_design.LaborHoursPerSquareMeter:0.00} h/m² × ${_design.ConstructionDollarsPerHour:0}/h";
        _costBuilding.Text = Dollars(bill.Building);
        _costBuildingDetail.Text = "Materials + labor";
        _costAdditional.Text = Dollars(bill.Additional);
        _costAdditionalDetail.Text = $"{Dollars(bill.Building)} × {_design.AdditionalPercent:0}%";
        _costLand.Text = Dollars(bill.Land);
        _costLandDetail.Text = $"{bill.LotArea:0.#} m² × ${_design.LandDollarsPerSquareMeter:0}/m²";
        _costTotal.Text = Dollars(bill.Total);
        _costDown.Text = Dollars(bill.DownPayment);
        _costDownDetail.Text = $"{_design.DownPaymentPercent:0}% of {Dollars(bill.Total)}";
        _costLoan.Text = Dollars(bill.Loan);
        _costLoanDetail.Text = "Property cost − down payment";
        _costMonthly.Text = Dollars(bill.MonthlyPayment);
        _costMonthlyDetail.Text = $"{_design.MortgagePercent:0.00}% nominal, {ZoneDesign.MortgageYears} years";
        _costAnnual.Text = Dollars(bill.AnnualPayment);
        _costAnnualDetail.Text = "12 × monthly payment";
        _costReal.Text = Dollars(bill.RealAnnualPayment);
        _costRealDetail.Text = $"Annual payment / (1 + {_design.InflationPercent:0.0}%)^{ZoneDesign.MortgageYears}";
        _costDebt.Text = _design.HouseholdIncome > 0f ? $"{bill.DebtToIncome * 100f:0.0}%" : "—";
        _costDebtDetail.Text = _design.HouseholdIncome > 0f
            ? $"{Dollars(bill.AnnualPayment)} / ${_design.HouseholdIncome:#,0}"
            : "No household income.";
        if (!building.HasBuilding)
        {
            _readout.Text = "These values leave no room for a building inside the setback.";
            return;
        }

        var floor = house.Floor;
        var needed = _design.RequestedFloorAreaMeters;
        _readout.Text =
            $"Building {building.Width:0.0} m × {building.Depth:0.0} m, {building.Floors} floors, {building.Height:0.#} m tall, {floor:0} m² livable, garage {_design.GarageM2:0} m². {_design.Households} households, {_design.PeoplePerHousehold:0.0} people each, {_design.ParkingPerHousehold:0.0} parking spaces each.";
        if (floor + 0.5f < needed)
            _readout.Text += $" The lot holds {floor:0} m². These households need {needed:0} m².";
    }

    private void SaveZone()
    {
        var name = _name.Text.Trim();
        if (name.Length == 0)
        {
            _note.Text = "Name the zone first.";
            return;
        }

        var existing = _saved.FirstOrDefault(zone => string.Equals(zone.Name, name, StringComparison.OrdinalIgnoreCase));
        var id = existing?.Id ?? Guid.NewGuid().ToString("N");
        ZoneStore.Write(_directory, new SavedZone(id, name, _design));
        _ = WritePreview(id, _design, reload: true);
        _note.Text = existing == null ? "Saved." : "Updated.";
    }

    private async Task WritePreview(string id, ZoneDesign design, bool reload)
    {
        var path = await ZonePictures.Write(this, _directory, id, design);
        if (reload)
            ReloadSaved(id);
        else if (path != null)
            ShowPreview(id, path);
    }

    private void ShowPreview(string id, string path)
    {
        foreach (var child in _grid.GetChildren())
        {
            if (child is SavedRoadCard card && card.RoadId == id)
                card.SetImage(path);
        }
    }

    private void LoadZone(int index)
    {
        if (index < 0 || index >= _saved.Count)
            return;
        var saved = _saved[index];
        _design = saved.Design;
        _name.Text = saved.Name;
        _loading = true;
        _households.Value = saved.Design.Households;
        _people.Value = saved.Design.PeoplePerHousehold;
        _living.Value = saved.Design.LivingSpacePerPersonM2;
        _parking.Value = saved.Design.ParkingPerHousehold;
        _garage.Value = saved.Design.GarageM2;
        _floors.Value = saved.Design.MaxFloors;
        _lotWidth.Value = saved.Design.LotWidthMeters;
        _lotDepth.Value = saved.Design.LotDepthMeters;
        _coverage.Value = saved.Design.Coverage * 100f;
        _front.Value = saved.Design.FrontSetbackMeters;
        _back.Value = saved.Design.BackSetbackMeters;
        _side.Value = saved.Design.SideSetbackMeters;
        _income.Value = saved.Design.HouseholdIncome;
        _construction.Value = saved.Design.ConstructionDollarsPerHour;
        _material.Value = saved.Design.MaterialDollarsPerCubicMeter;
        _land.Value = saved.Design.LandDollarsPerSquareMeter;
        _laborHours.Value = saved.Design.LaborHoursPerSquareMeter;
        _additional.Value = saved.Design.AdditionalPercent;
        _down.Value = saved.Design.DownPaymentPercent;
        _mortgage.Value = saved.Design.MortgagePercent;
        _inflation.Value = saved.Design.InflationPercent;
        _loading = false;
        SelectSaved(index);
        Refresh();
        _note.Text = "Loaded.";
    }

    private void DeleteZone()
    {
        if (_selected < 0 || _selected >= _saved.Count)
            return;
        ZoneStore.Delete(_directory, _saved[_selected].Id);
        ReloadSaved(null);
        _note.Text = "Deleted.";
    }

    private void SelectSaved(int index)
    {
        _selected = index >= 0 && index < _saved.Count ? index : -1;
        for (var i = 0; i < _grid.GetChildCount(); i++)
        {
            if (_grid.GetChild(i) is SavedRoadCard card)
                card.SetSelected(i == _selected);
        }
    }

    private void ReloadSaved(string? selectId)
    {
        _saved.Clear();
        _saved.AddRange(ZoneStore.ReadAll(_directory).OrderBy(zone => zone.Name, StringComparer.OrdinalIgnoreCase));
        foreach (var child in _grid.GetChildren())
            child.Free();
        var selected = -1;
        for (var i = 0; i < _saved.Count; i++)
        {
            var index = i;
            var zone = _saved[i];
            if (zone.Id == selectId)
                selected = i;
            var card = new SavedRoadCard(zone.Id, zone.Name, ZoneStore.PreviewPath(_directory, zone.Id));
            card.Activated += load =>
            {
                SelectSaved(index);
                if (load)
                    LoadZone(index);
            };
            _grid.AddChild(card);
            _ = WritePreview(zone.Id, zone.Design, reload: false);
        }

        SelectSaved(selected);
    }

    private Control BuildMeasures()
    {
        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(340, 0),
        };
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;
        panel.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        panel.AddChild(scroll);
        var box = new VBoxContainer();
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(box);
        box.AddChild(UiKit.Body("House"));
        _wall = MeasureRow(box, "Wall area");
        _footprint = MeasureRow(box, "Building footprint");
        _gross = MeasureRow(box, "Gross floor area");
        _floor = MeasureRow(box, "Total floor area");
        _livableFloor = MeasureRow(box, "Livable floor");
        _free = MeasureRow(box, "Free space");
        _lot = MeasureRow(box, "Lot area");
        _density = MeasureRow(box, "Population density");
        box.AddChild(new HSeparator());
        box.AddChild(UiKit.Body("Cost"));
        _costMaterials = CostRow(box, "Materials", out _costMaterialsDetail);
        _costLabor = CostRow(box, "Labor", out _costLaborDetail);
        _costBuilding = CostRow(box, "Building", out _costBuildingDetail);
        _costAdditional = CostRow(box, "Additional", out _costAdditionalDetail);
        _costLand = CostRow(box, "Land", out _costLandDetail);
        _costTotal = MeasureRow(box, "Property cost");
        _costDown = CostRow(box, "Down payment", out _costDownDetail);
        _costLoan = CostRow(box, "Loan", out _costLoanDetail);
        _costMonthly = CostRow(box, "Monthly payment", out _costMonthlyDetail);
        _costAnnual = CostRow(box, "Annual payment", out _costAnnualDetail);
        _costReal = CostRow(box, "Real payment", out _costRealDetail);
        _costDebt = CostRow(box, "Debt-to-income", out _costDebtDetail);
        box.AddChild(new HSeparator());
        box.AddChild(BuildLibrary());
        return panel;
    }

    private static Label MeasureRow(VBoxContainer box, string caption)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        var name = new Label
        {
            Text = caption,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        name.AddThemeColorOverride("font_color", UiKit.Muted);
        var value = new Label
        {
            Text = "—",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        value.AddThemeColorOverride("font_color", UiKit.Text);
        row.AddChild(name);
        row.AddChild(value);
        box.AddChild(row);
        return value;
    }

    private static string Area(float meters) => $"{meters:0.#} m²";

    private static string Dollars(float amount) => $"${amount:#,0}";

    private static Label CostRow(VBoxContainer box, string caption, out Label detail)
    {
        var amount = MeasureRow(box, caption);
        detail = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        detail.AddThemeFontSizeOverride("font_size", 12);
        detail.AddThemeColorOverride("font_color", UiKit.Muted);
        box.AddChild(detail);
        return amount;
    }

    private static HBoxContainer Field(string label, Control control)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        var caption = new Label
        {
            Text = label,
            CustomMinimumSize = new Vector2(200, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        caption.AddThemeColorOverride("font_color", UiKit.Text);
        control.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(caption);
        row.AddChild(control);
        return row;
    }

    private static SpinBox SetbackSpin(double value)
    {
        var spin = Spin(0, 20, value, 0.5, false);
        spin.Suffix = " m";
        return spin;
    }

    private static SpinBox Spin(double min, double max, double value, double step, bool rounded)
    {
        return new SpinBox
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            Value = value,
            Rounded = rounded,
            AllowGreater = false,
            AllowLesser = false,
            CustomMinimumSize = new Vector2(0, 36),
        };
    }
}

public static class ZonePictures
{
    public static async Task<string?> Write(Node host, string directory, string id, ZoneDesign design)
    {
        var pixels = ZonePreview.SnapshotSize;
        var hi = new Vector2I(pixels.X * 2, pixels.Y * 2);
        var viewport = new SubViewport
        {
            Size = hi,
            TransparentBg = false,
            Disable3D = true,
            HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        var view = new ZonePreview
        {
            Design = design,
            Position = Vector2.Zero,
            Size = new Vector2(hi.X, hi.Y),
            CustomMinimumSize = new Vector2(hi.X, hi.Y),
        };
        viewport.AddChild(view);
        host.AddChild(viewport);
        await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = viewport.GetTexture().GetImage();
        viewport.QueueFree();
        var path = ZoneStore.PreviewPath(directory, id);
        if (image == null || image.GetWidth() <= 1)
            return null;
        image.Resize(pixels.X, pixels.Y, Image.Interpolation.Lanczos);
        image.SavePng(path);
        return path;
    }
}

public partial class ZonePreview : Control
{
    public static readonly Vector2I SnapshotSize = new(720, 320);
    private const float RoadMeters = 6f;

    public ZoneDesign Design { get; set; } = ZoneDesign.Residential();

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.11f, 0.12f, 0.14f));
        if (Size.X < 16f || Size.Y < 16f)
            return;
        var gap = 8f;
        var half = (Size.X - gap) * 0.5f;
        DrawTop(new Rect2(0, 0, half, Size.Y));
        DrawSide(new Rect2(half + gap, 0, half, Size.Y));
    }

    private void DrawTop(Rect2 area)
    {
        var font = ThemeDB.FallbackFont;
        DrawString(font, area.Position + new Vector2(16, 26), "Top down", HorizontalAlignment.Left, -1, 18, UiKit.Text);
        var plot = new Rect2(area.Position.X + 16, area.Position.Y + 40, Math.Max(8, area.Size.X - 32), Math.Max(8, area.Size.Y - 64));
        var building = Design.Building();
        var metersWide = Math.Max(Design.LotWidthMeters, 1f);
        var metersDeep = Design.DepthMeters + RoadMeters;
        if (!TryFit(plot, metersWide, metersDeep, out var origin, out var scale))
            return;

        var road = new Rect2(origin.X, origin.Y + Design.DepthMeters * scale, metersWide * scale, RoadMeters * scale);
        DrawRect(road, RoadPaint);
        var parcel = new Rect2(origin.X, origin.Y, metersWide * scale, Design.DepthMeters * scale);
        DrawRect(parcel, Yard);
        DrawBuildable(parcel, scale);
        DrawBuilding(parcel, building, scale);
        DrawRect(parcel, new Color(1, 1, 1, 0.35f), false, 1.5f);
        DrawString(font, new Vector2(parcel.Position.X, area.End.Y - 8), $"{Design.LotWidthMeters:0.#} m wide", HorizontalAlignment.Left, parcel.Size.X, 14, UiKit.Muted);
    }

    private void DrawSide(Rect2 area)
    {
        var font = ThemeDB.FallbackFont;
        DrawString(font, area.Position + new Vector2(16, 26), "Side", HorizontalAlignment.Left, -1, 18, UiKit.Text);
        var plot = new Rect2(area.Position.X + 16, area.Position.Y + 40, Math.Max(8, area.Size.X - 32), Math.Max(8, area.Size.Y - 64));
        var drawing = new Rect2(plot.Position.X, plot.Position.Y + 36f, plot.Size.X, Math.Max(8f, plot.Size.Y - 36f));
        var building = Design.Building();
        var metersWide = RoadMeters + Design.DepthMeters;
        var roof = building.HasBuilding ? RoofRise(MathF.Min(building.Width, building.Depth)) : 0f;
        var metersHigh = Math.Max(building.HasBuilding ? building.Height + roof : ZoneDesign.FloorHeightMeters, 12f) + 4f;
        if (!TryFit(drawing, metersWide, metersHigh, out var origin, out var scale))
            return;

        var ground = origin.Y + metersHigh * scale;
        var road = new Rect2(origin.X, ground - 3f, RoadMeters * scale, 3f);
        DrawRect(new Rect2(origin.X + RoadMeters * scale, ground - 3f, Design.DepthMeters * scale, 3f), Yard);
        DrawRect(road, RoadPaint);
        DrawLine(new Vector2(origin.X, ground), new Vector2(origin.X + metersWide * scale, ground), new Color(0.85f, 0.86f, 0.88f), 1.5f);
        if (building.HasBuilding)
        {
            var x = origin.X + (RoadMeters + building.Y) * scale;
            var height = building.Height * scale;
            var rect = new Rect2(x, ground - height, building.Depth * scale, height);
            DrawRect(rect, Fill);
            DrawRect(rect, new Color(1, 1, 1, 0.55f), false, 1.5f);
            var line = new Color(1, 1, 1, 0.28f);
            for (var floor = 1; floor < building.Floors; floor++)
            {
                var y = ground - floor * ZoneDesign.FloorHeightMeters * scale;
                DrawLine(new Vector2(rect.Position.X, y), new Vector2(rect.End.X, y), line, 1f);
            }

            var gable = building.Depth <= building.Width;
            var peak = gable ? DrawGable(rect, roof * scale) : DrawEaves(rect, roof * scale);
            DrawPriceTag(font, peak);
        }

        DrawString(font, new Vector2(plot.Position.X, area.End.Y - 8), $"{Design.DepthMeters:0.#} m deep", HorizontalAlignment.Left, plot.Size.X, 14, UiKit.Muted);
    }

    /// <summary>
    /// The gable end, seen when the ridge runs across the width and the slope spans the depth.
    /// </summary>
    private Vector2 DrawGable(Rect2 walls, float rise)
    {
        var eaves = walls.Position.Y;
        var left = new Vector2(walls.Position.X, eaves);
        var right = new Vector2(walls.End.X, eaves);
        var peak = new Vector2(walls.Position.X + walls.Size.X * 0.5f, eaves - rise);
        var roof = new Color(0.22f, 0.45f, 0.28f);
        DrawPolygon(new[] { left, peak, right }, new[] { roof, roof, roof });
        DrawLine(left, peak, new Color(1, 1, 1, 0.55f), 1.5f);
        DrawLine(peak, right, new Color(1, 1, 1, 0.55f), 1.5f);
        return peak;
    }

    /// <summary>
    /// The eaves side, seen when the ridge runs along the depth and the slope spans the width.
    /// That rise is the lower one when the house is deeper than it is wide.
    /// </summary>
    private Vector2 DrawEaves(Rect2 walls, float rise)
    {
        var eaves = walls.Position.Y;
        var roof = new Rect2(walls.Position.X, eaves - rise, walls.Size.X, rise);
        DrawRect(roof, new Color(0.22f, 0.45f, 0.28f));
        var edge = new Color(1, 1, 1, 0.55f);
        DrawLine(new Vector2(roof.Position.X, roof.Position.Y), new Vector2(roof.End.X, roof.Position.Y), edge, 1.5f);
        DrawLine(new Vector2(roof.Position.X, eaves), new Vector2(roof.Position.X, roof.Position.Y), edge, 1.5f);
        DrawLine(new Vector2(roof.End.X, eaves), new Vector2(roof.End.X, roof.Position.Y), edge, 1.5f);
        return new Vector2(roof.Position.X + roof.Size.X * 0.5f, roof.Position.Y);
    }

    private static float RoofRise(float span) => span * 0.5f * MathF.Tan(30f * MathF.PI / 180f);

    private void DrawPriceTag(Font font, Vector2 peak)
    {
        var text = $"${Design.Cost().Total:#,0}";
        const int size = 16;
        var textSize = font.GetStringSize(text, HorizontalAlignment.Left, -1, size);
        var width = textSize.X + 16f;
        var height = 24f;
        var x = peak.X - width * 0.5f;
        var y = Math.Max(28f, peak.Y - height - 8f);
        var tag = new Rect2(x, y, width, height);
        DrawRect(tag, new Color(0.93f, 0.78f, 0.22f));
        DrawString(font, new Vector2(tag.Position.X + 8f, tag.Position.Y + 17f), text, HorizontalAlignment.Left, -1, size, new Color(0.15f, 0.12f, 0.05f));
        DrawLine(new Vector2(peak.X, tag.End.Y), peak, new Color(0.93f, 0.78f, 0.22f), 1.5f);
    }

    private void DrawBuildable(Rect2 parcel, float scale)
    {
        var side = Design.SideSetbackMeters * scale;
        var front = Design.FrontSetbackMeters * scale;
        var back = Design.BackSetbackMeters * scale;
        if ((side < 1f && front < 1f && back < 1f)
            || side * 2f >= parcel.Size.X - 1f
            || front + back >= parcel.Size.Y - 1f)
            return;
        var inner = new Rect2(
            parcel.Position.X + side,
            parcel.Position.Y + back,
            parcel.Size.X - side * 2f,
            parcel.Size.Y - front - back);
        DrawRect(inner, new Color(1, 1, 1, 0.28f), false, 1f);
    }

    private void DrawBuilding(Rect2 parcel, ZoneBuilding building, float scale)
    {
        if (!building.HasBuilding)
            return;
        var rect = new Rect2(
            parcel.Position.X + building.X * scale,
            parcel.End.Y - (building.Y + building.Depth) * scale,
            building.Width * scale,
            building.Depth * scale);
        DrawRect(rect, Fill);
        DrawRect(rect, new Color(1, 1, 1, 0.7f), false, 1.5f);
    }

    private static bool TryFit(Rect2 plot, float metersWide, float metersHigh, out Vector2 origin, out float scale)
    {
        scale = Math.Min(plot.Size.X / metersWide, plot.Size.Y / metersHigh);
        if (scale <= 0.01f)
        {
            origin = Vector2.Zero;
            return false;
        }

        var drawn = new Vector2(metersWide * scale, metersHigh * scale);
        origin = plot.Position + (plot.Size - drawn) * 0.5f;
        return true;
    }

    private static readonly Color Yard = new(0.23f, 0.32f, 0.22f);
    private static readonly Color RoadPaint = new(90f / 255f, 98f / 255f, 112f / 255f);
    private static readonly Color Fill = new(86f / 255f, 168f / 255f, 96f / 255f);
}

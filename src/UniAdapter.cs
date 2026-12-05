using System;
using System.Collections.Generic;
using System.Linq;
using KSP.Localization;
using UniAdapterMod.Core;
using UnityEngine;
using Material = UnityEngine.Material;

namespace UniAdapterMod
{
    /// <summary>
    /// The adapter's part module (todo/adapter-tz.md, stages А2–А5). The class name is the MODULE name in the part
    /// config, craft files and saves (Homestead reads ref_cost from the part config node "MODULE { name = UniAdapter }"
    /// without a reference to this DLL).
    ///
    /// A thin shell over the pure rules in Core/: the persistent fields hold what the player set; on load (OnLoad,
    /// OnStart) and after each change in the editor the module puts the shape into the limits, computes mass, cost, node
    /// sizes, strength and heat, and writes them into the part: attach nodes (before joints are made), breakingForce /
    /// breakingTorque, maxTemp / skinMaxTemp, the mass and cost modifiers (difference to the part config's own mass and
    /// cost). Geometry (А3): its own visible mesh, 12 convex collider pieces, two drag cubes ("open" and "closed" ends)
    /// mixed by how much the neighbours cover the ends; in the editor a change moves the neighbours and applies to the
    /// symmetry counterparts. The link checkbox (А4): strength and node sizes copied from the neighbours on every attach
    /// and detach in the editor, kept as saved in flight. Material by the tech tree (А5): the lightest open one of the
    /// heat step, chosen in the editor and when built from a craft file in flight, kept once built. The window (А6):
    /// the stock part window — controls on the persistent fields in the editor, a totals line with the warnings in
    /// both scenes, the button "diameters by the neighbours"; every control calls the public editor action.
    /// </summary>
    public class UniAdapter : PartModule, IPartMassModifier, IPartCostModifier
    {
        // ------------------------------------------------------------------ model numbers (from the config only)
        // The keys of balance.toml [adapter], plus [frame] price_per_t and the computed ref_cost, written by
        // tools/gen_config.py. Plain [KSPField] — not persistent: craft files and saves must not carry an old number
        // after the model changes (ТЗ А7 п. 2). A new number key in [adapter] needs a field here: the generator's check
        // (--strict, every build) tells model fields ("[KSPField]" exactly) from persistent ones by that spelling.
        // The module computes from the parsed MODULE node (Core/AdapterModel.cs), these fields are for reading in game.

        /// <summary>Cost of the reference configuration (10 -> 10 m x 20 m, aluminium, ordinary, k = 1), funds, rounded
        /// to whole funds by the generator (22424.2 -> 22424).</summary>
        [KSPField] public double ref_cost;
        /// <summary>Price of a ton of structure, funds per ton (balance.toml [frame] price_per_t).</summary>
        [KSPField] public double price_per_t;

        [KSPField] public double d_step_m;
        [KSPField] public double l_min_m;
        [KSPField] public double l_max_per_d;
        [KSPField] public double l_step_m;
        [KSPField] public double half_angle_max_deg;
        [KSPField] public double c_sqrt;
        [KSPField] public double sigma_min;
        [KSPField] public double ring_kg_per_m;
        [KSPField] public double bf_base_kN;
        [KSPField] public double bf_d_ref_m;
        [KSPField] public double k_min;
        [KSPField] public double k_max;
        [KSPField] public double k_step;
        [KSPField] public double s_zero_below_m;
        [KSPField] public double d_per_size_m;
        [KSPField] public int offset_min;
        [KSPField] public int offset_max;
        [KSPField] public int node_size_min;
        [KSPField] public bool link_default_on;
        [KSPField] public bool link_strength_capped;

        // ------------------------------------------------------------------ what the player sets (ТЗ А2 п. 1)
        // Initial values of a new part come from the part config (the generator writes the prefab's setting there).
        // The window's controls (ТЗ А6 п. 1) sit on these fields, editor only; limits, texts and handlers are set in
        // SetupWindow. The UI attribute goes before [KSPField(isPersistant = true ...)]: the generator's check finds the
        // persistent fields by "[KSPField(isPersistant = true ...)] public".

        [UI_FloatRange(scene = UI_Scene.Editor, minValue = 0.125f, maxValue = 10f, stepIncrement = 0.0625f)]
        [KSPField(isPersistant = true, guiActiveEditor = true, guiFormat = "0.0###")] public float diameterTop = 2.5f;
        [UI_FloatRange(scene = UI_Scene.Editor, minValue = 0.125f, maxValue = 10f, stepIncrement = 0.0625f)]
        [KSPField(isPersistant = true, guiActiveEditor = true, guiFormat = "0.0###")] public float diameterBottom = 1.25f;
        [UI_FloatRange(scene = UI_Scene.Editor, minValue = 0.1f, maxValue = 20f, stepIncrement = 0.05f)]
        [KSPField(isPersistant = true, guiActiveEditor = true, guiFormat = "0.0#")] public float length = 1f;
        /// <summary>Strength multiplier k by hand.</summary>
        [UI_FloatRange(scene = UI_Scene.Editor, minValue = 0.5f, maxValue = 2f, stepIncrement = 0.25f)]
        [KSPField(isPersistant = true, guiActiveEditor = true, guiFormat = "0.0#")] public float strengthK = 1f;
        /// <summary>Node size offsets from the rule, −1…+1 (the window edits them through uiNodeTop / uiNodeBottom:
        /// the stock slider reads and writes float fields only).</summary>
        [KSPField(isPersistant = true)] public int nodeOffsetTop;
        [KSPField(isPersistant = true)] public int nodeOffsetBottom;
        /// <summary>Heat step id (HEAT nodes of the config: h0 ordinary, h1 heat-resistant). The window offers the open
        /// steps only.</summary>
        [UI_ChooseOption(scene = UI_Scene.Editor)]
        [KSPField(isPersistant = true, guiActiveEditor = true)] public string heatStep = "h0";
        /// <summary>Material id (MATERIAL nodes): the lightest open one of the heat step, chosen by the tech tree in the
        /// editor and when built from a craft file (ТЗ А5); kept once built.</summary>
        [KSPField(isPersistant = true)] public string material = "al";
        /// <summary>Heat-resistant step: the best open ordinary material at the choice — km is never below its k
        /// ("not lighter than the ordinary one", ТЗ А5 п. 2). Empty for the ordinary step.</summary>
        [KSPField(isPersistant = true)] public string materialFloor = "";
        /// <summary>The link checkbox "as the stiffest neighbour" (А4); with it the copied values below.</summary>
        [UI_Toggle(scene = UI_Scene.Editor)]
        [KSPField(isPersistant = true, guiActiveEditor = true)] public bool linkOn;
        [KSPField(isPersistant = true)] public float linkBreakingForce;
        [KSPField(isPersistant = true)] public float linkBreakingTorque;
        [KSPField(isPersistant = true)] public int linkNodeTop = -1;
        [KSPField(isPersistant = true)] public int linkNodeBottom = -1;
        /// <summary>
        /// "Built" mark (ТЗ А2 п. 8): cleared in the editor (a craft file from the editor never has it), set at the first
        /// OnStart in flight. Without it in flight the part was just built from a craft file (launch from the VAB, a
        /// shipyard) — then the material is chosen by the tree (А5); with it the part keeps what it has.
        /// </summary>
        [KSPField(isPersistant = true)] public bool built;
        /// <summary>The last choice by the tree reset an unopened heat step to the ordinary one (the window says so,
        /// ТЗ А5 п. 3).</summary>
        public bool heatReset;
        /// <summary>The last edit pulled the length into its limits (the window says so until the next edit). Not
        /// serialized: a copy of the part (Alt-click, symmetry) must not show a warning it never logged.</summary>
        [NonSerialized] public bool lengthPulled;

        // ------------------------------------------------------------------ the window (ТЗ А6), not saved

        /// <summary>Window copies of the node offsets (the stock slider handles float fields only).</summary>
        [UI_FloatRange(scene = UI_Scene.Editor, minValue = -1f, maxValue = 1f, stepIncrement = 1f)]
        [KSPField(guiActiveEditor = true, guiFormat = "+0;-0;0")] public float uiNodeTop;
        [UI_FloatRange(scene = UI_Scene.Editor, minValue = -1f, maxValue = 1f, stepIncrement = 1f)]
        [KSPField(guiActiveEditor = true, guiFormat = "+0;-0;0")] public float uiNodeBottom;
        /// <summary>The totals line (ТЗ А6 п. 3), several lines: mass and cost, nodes and strength, heat and material,
        /// what sets the mass, the warnings. Editor and flight; in flight the window shows only this.</summary>
        [KSPField(guiActive = true, guiActiveEditor = true)] public string infoTotals = "";

        // ------------------------------------------------------------------ results (read by tests through MCP)

        /// <summary>The last evaluation: mass, cost, node sizes, strength, heat, what sets the mass; with the link
        /// checkbox — by the copied values, with its warnings (StrengthCapped, NeighbourUnusual).</summary>
        public Result last;
        /// <summary>The same shape without the link checkbox: what a neighbouring adapter copies from this one (ТЗ А4
        /// п. 3 — never what this one copied itself, so a chain cannot feed itself).</summary>
        public Result own;
        /// <summary>How many kg the checkbox adds with the current neighbours (the window shows it before the checkbox
        /// is on, ТЗ А4 п. 1); editor only, refreshed on every attach / detach.</summary>
        public double linkGainKg;
        /// <summary>Mass and cost minus the part config's own (what the modifiers return; GetModuleMass is called every
        /// physics frame in flight, so these are stored, not computed there).</summary>
        public float massDelta, costDelta;
        /// <summary>The model failed to load (logged once); the module then changes nothing on the part.</summary>
        public bool inert;
        /// <summary>Share of the ends closed by the neighbours, 0…1: weight of the "closed" drag cube (ТЗ А3 п. 3).</summary>
        public double cover;
        /// <summary>Drag cubes rendered by this part (each render clones the part: tests count them).</summary>
        public int dragRenders;

        const string Tag = "[UniAdapter]";
        const string ColliderName = "UniAdapterCollider", CapsName = "UniAdapterCaps";
        const string CubeOpen = "UniAdapterOpen", CubeClosed = "UniAdapterClosed";
        /// <summary>In the editor the drag cubes are rendered this long after the last change, not on every step of a
        /// slider: each render clones the part (ТЗ А3 п. 3).</summary>
        const float DragRenderDelay = 0.3f;

        static readonly Dictionary<string, AdapterModel> models = new Dictionary<string, AdapterModel>();
        static readonly HashSet<string> reported = new HashSet<string>();
        static Material shellMaterial;
        AdapterModel model;

        // Geometry of this part. Private and not [SerializeField]: Unity does not copy them into a clone (Alt-copy,
        // symmetry, the drag-cube render), so a clone builds its own meshes instead of editing or destroying ours.
        Transform modelRoot;
        MeshFilter shellFilter;
        MeshCollider[] colliders;
        Mesh shellMesh;
        Mesh[] colliderMeshes;
        bool hasGeometry;
        double geoTop, geoBottom, geoLength;  // the shape the meshes were built for
        bool dragDirty;
        float dragDirtySince;
        bool subscribed, subscribedEditor;
        /// <summary>The neighbours may have changed (editor): read them in the next Update, after the editor has
        /// finished linking the nodes.</summary>
        bool linkDirty;
        /// <summary>The material is to be chosen by the tree, but the tree is not known yet (career without
        /// ResearchAndDevelopment.Instance): Update retries.</summary>
        bool treePending;

        // ------------------------------------------------------------------ KSP hooks

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            // The part config itself (prefab compile) carries the model; craft files and saves do not.
            if (node.HasNode("MATERIAL"))
                model = ParseModel(node, part.partInfo?.name ?? part.name);
            // The prefab gets its mesh and colliders here, before the game takes its icon and part.collider (ТЗ А3 п. 1).
            Recalculate(loading: true);
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            // The material by the current tree (ТЗ А5 п. 2–3): in the editor every part (new from the list, a copy, a
            // loaded craft), in flight a part just built from a craft file (launch, shipyard). Never the prefab (it is
            // never started) and never a part that has flown (built): it keeps its material.
            if (HighLogic.LoadedSceneIsEditor || HighLogic.LoadedSceneIsFlight && !built) ChooseByTree();
            Recalculate(loading: true);
            if (HighLogic.LoadedSceneIsEditor)
                built = false;
            else if (HighLogic.LoadedSceneIsFlight && !built && !treePending)
                built = true;
            // part.mass = prefab mass + modifiers now, not from the first physics frame: shipyards read part.mass
            // after OnStart (ТЗ А2 п. 5).
            if (!inert) part.UpdateMass();
            // a loaded part with the checkbox on shows its link warnings in the window at once: they go to the log too
            if (linkOn && (HighLogic.LoadedSceneIsEditor || HighLogic.LoadedSceneIsFlight)) LogLink();

            if (HighLogic.LoadedSceneIsEditor || HighLogic.LoadedSceneIsFlight)
            {
                SetupWindow();
                // Instance methods only: a static handler breaks EventData.Add (project memory). Not in OnAwake: the
                // drag-cube render clones the part, the clone gets OnAwake but no OnStart (ТЗ А4 п. 6).
                GameEvents.onEditorShipModified.Add(OnEditorShipModified);
                GameEvents.onVesselWasModified.Add(OnVesselWasModified);
                subscribed = true;
                // Rendered from Update: the neighbours have started by then and their drag cubes are there.
                MarkDragDirty();
            }
            if (HighLogic.LoadedSceneIsEditor)
            {
                // The link checkbox follows attaching and detaching in the editor only; in flight it keeps the
                // saved values (ТЗ А4 п. 5–6).
                GameEvents.onEditorPartEvent.Add(OnEditorPartEvent);
                subscribedEditor = true;
                linkDirty = true;
            }
        }

        void OnDestroy()
        {
            if (subscribed)
            {
                GameEvents.onEditorShipModified.Remove(OnEditorShipModified);
                GameEvents.onVesselWasModified.Remove(OnVesselWasModified);
            }
            if (subscribedEditor) GameEvents.onEditorPartEvent.Remove(OnEditorPartEvent);
            if (shellMesh != null) Destroy(shellMesh);
            if (colliderMeshes != null)
                foreach (Mesh m in colliderMeshes)
                    if (m != null) Destroy(m);
        }

        void Update()
        {
            if (treePending) RetryTree();
            if (linkDirty && HighLogic.LoadedSceneIsEditor)
            {
                linkDirty = false;
                RefreshLink();
            }
            if (!dragDirty) return;
            if (HighLogic.LoadedSceneIsEditor && Time.realtimeSinceStartup - dragDirtySince < DragRenderDelay) return;
            RenderDragCubes();
        }

        void OnEditorShipModified(ShipConstruct ship)
        {
            ApplyCover();
            // also a neighbouring adapter's own change (its strength, its node offsets)
            linkDirty = true;
        }

        void OnEditorPartEvent(ConstructionEventType type, Part p) => linkDirty = true;

        void OnVesselWasModified(Vessel v)
        {
            // A neighbour left (decoupling, undocking, a broken joint): the end it covered is open now. Any vessel: after
            // a split this part may be in the new one.
            if (part.vessel != null) ApplyCover();
        }

        public float GetModuleMass(float defaultMass, ModifierStagingSituation sit) => massDelta;
        public ModifierChangeWhen GetModuleMassChangeWhen() => ModifierChangeWhen.FIXED;
        public float GetModuleCost(float defaultCost, ModifierStagingSituation sit) => costDelta;
        public ModifierChangeWhen GetModuleCostChangeWhen() => ModifierChangeWhen.FIXED;

        // ------------------------------------------------------------------ editor actions (the window calls these; А6)
        // Each applies to this part and its symmetry counterparts (ТЗ А3 п. 5).

        /// <summary>Diameters and length, m. Out of limits — put into them; a pulled length is logged (the window says it).</summary>
        public void SetShape(float diameterTop, float diameterBottom, float length) => ForSymmetry(m =>
        {
            m.diameterTop = diameterTop;
            m.diameterBottom = diameterBottom;
            m.length = length;
        });

        public void SetStrength(float k) => ForSymmetry(m => m.strengthK = k);

        public void SetNodeOffsets(int top, int bottom) => ForSymmetry(m =>
        {
            m.nodeOffsetTop = top;
            m.nodeOffsetBottom = bottom;
        });

        /// <summary>Heat step (HEAT id); the material is the best open one of it by the tree, an unopened step falls back
        /// to the ordinary one with a warning (ТЗ А5 п. 2–3). Editor only: a built part keeps its material.</summary>
        public void SetHeatStep(string id)
        {
            if (!HighLogic.LoadedSceneIsEditor)
            {
                Debug.LogWarning($"{Tag} {Who}: SetHeatStep({id}) outside the editor — ignored, the material stays");
                return;
            }
            ForSymmetry(m =>
            {
                m.heatStep = id;
                m.ChooseByTree();
            });
        }

        /// <summary>The link checkbox "as the stiffest neighbour" (ТЗ А4). On — the neighbours are copied now and after
        /// every attach / detach in the editor; off — the copies are cleared, the hand setting acts again. Editor only:
        /// in flight the adapter keeps what it was built with (ТЗ А4 п. 5).</summary>
        public void SetLink(bool on)
        {
            if (!HighLogic.LoadedSceneIsEditor)
            {
                Debug.LogWarning($"{Tag} {Who}: SetLink({on}) outside the editor — ignored, the saved values stay");
                return;
            }
            ForSymmetry(m =>
            {
                m.linkOn = on;
                m.StoreLink(on ? m.ReadLink(out _) : (Link?)null);
                // a neighbouring adapter not started yet was skipped: read again next frame
                m.linkDirty = true;
            }, after: m => m.LogLink());
        }

        /// <summary>The button "diameters by the neighbours" (ТЗ А6 п. 2): each end with a part on it takes that part's
        /// diameter — a neighbouring adapter the diameter of its end, another part its profile nominal or its drag
        /// cube's size across the axis (Core DiameterByNeighbour; a fairing — its profiles only, see DiameterFrom); an
        /// end with nothing to take stays. The length is
        /// pulled into its limits as by any change. Symmetry counterparts take the same diameters.</summary>
        [KSPEvent(guiActiveEditor = true, guiActive = false)]
        public void SetDiametersByNeighbours()
        {
            if (!HighLogic.LoadedSceneIsEditor)
            {
                Debug.LogWarning($"{Tag} {Who}: SetDiametersByNeighbours outside the editor — ignored");
                return;
            }
            AdapterModel m = Model;
            if (m == null || inert) return;
            double? top = DiameterFrom("top", m), bottom = DiameterFrom("bottom", m);
            if (top == null && bottom == null)
            {
                Debug.Log($"{Tag} {Who}: diameters by the neighbours — nothing to take on either end, shape kept");
                return;
            }
            SetShape((float)(top ?? diameterTop), (float)(bottom ?? diameterBottom), length);
        }

        void ForSymmetry(Action<UniAdapter> change, Action<UniAdapter> after = null)
        {
            change(this);
            Edited();
            after?.Invoke(this);
            foreach (Part p in part.symmetryCounterparts)
            {
                UniAdapter other = p != null ? p.FindModuleImplementing<UniAdapter>() : null;
                if (other == null || other == this) continue;
                change(other);
                other.Edited();
                after?.Invoke(other);
            }
        }

        void Edited()
        {
            Recalculate(loading: false);
            if (inert) return;
            part.UpdateMass();
            // KSP-Recall's AttachedOnEditor keeps the nodes it saw last and restores them; this tells it ours changed
            // (the event TweakScale sends, with the part's InstanceID).
            var data = new BaseEventDetails(BaseEventDetails.Sender.USER);
            data.Set<int>("InstanceID", part.GetInstanceID());
            part.SendEvent("OnPartAttachmentNodesChanged", data, 0);
            if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null && EditorLogic.fetch.ship != null)
                GameEvents.onEditorShipModified.Fire(EditorLogic.fetch.ship);
        }

        // ------------------------------------------------------------------ the window (ТЗ А6)

        /// <summary>SetupWindow has run (OnStart): before it the fields have no texts and handlers yet.</summary>
        bool windowReady;
        /// <summary>The heat steps the chooser offers now (model order, comma-joined): a change rebuilds the window.</summary>
        string shownHeatSteps;

        /// <summary>
        /// Texts, limits and handlers of the window's controls (OnStart in the editor and in flight; the controls are
        /// editor only, the totals line is in both). Each control calls the same public method the tests call (ТЗ
        /// «Общие правила»), and the method applies the change to the symmetry counterparts itself — so the stock window
        /// neither copies the field to them (affectSymCounterparts) nor fires onEditorShipModified (Edited does).
        /// </summary>
        void SetupWindow()
        {
            Label(nameof(diameterTop), "#UniAdapter_diameterTop", "#UniAdapter_unit_m");
            Label(nameof(diameterBottom), "#UniAdapter_diameterBottom", "#UniAdapter_unit_m");
            Label(nameof(length), "#UniAdapter_length", "#UniAdapter_unit_m");
            Label(nameof(strengthK), "#UniAdapter_strength", null);
            Label(nameof(uiNodeTop), "#UniAdapter_nodeTop", null);
            Label(nameof(uiNodeBottom), "#UniAdapter_nodeBottom", null);
            Label(nameof(heatStep), "#UniAdapter_heat", null);
            Label(nameof(linkOn), "#UniAdapter_link", null);
            Label(nameof(infoTotals), "#UniAdapter_totals", null);
            Events[nameof(SetDiametersByNeighbours)].guiName = Localizer.Format("#UniAdapter_byNeighbours");

            AdapterModel m = Model;
            if (m != null)
            {
                Range(nameof(diameterTop), m.DMin, m.DMax, m.DStep);
                Range(nameof(diameterBottom), m.DMin, m.DMax, m.DStep);
                Range(nameof(strengthK), m.KMin, m.KMax, m.KStep);
            }
            Hook(nameof(diameterTop), (f, old) => SetShape(diameterTop, diameterBottom, length));
            Hook(nameof(diameterBottom), (f, old) => SetShape(diameterTop, diameterBottom, length));
            Hook(nameof(length), (f, old) => SetShape(diameterTop, diameterBottom, length));
            Hook(nameof(strengthK), (f, old) => SetStrength(strengthK));
            Hook(nameof(uiNodeTop), (f, old) => SetNodeOffsets(Mathf.RoundToInt(uiNodeTop), Mathf.RoundToInt(uiNodeBottom)));
            Hook(nameof(uiNodeBottom), (f, old) => SetNodeOffsets(Mathf.RoundToInt(uiNodeTop), Mathf.RoundToInt(uiNodeBottom)));
            Hook(nameof(heatStep), (f, old) => SetHeatStep(heatStep));
            Hook(nameof(linkOn), (f, old) => SetLink(linkOn));
            windowReady = true;
            UpdateWindow();
        }

        void Label(string field, string name, string units)
        {
            BaseField f = Fields[field];
            f.guiName = Localizer.Format(name);
            // the space here: the config parser trims it off the text's start
            if (units != null) f.guiUnits = " " + Localizer.Format(units);
        }

        void Range(string field, double min, double max, double step)
        {
            if (Fields[field].uiControlEditor is UI_FloatRange r)
            {
                r.minValue = (float)min;
                r.maxValue = (float)max;
                r.stepIncrement = (float)step;
            }
        }

        void Hook(string field, Callback<BaseField, object> handler)
        {
            UI_Control c = Fields[field].uiControlEditor;
            if (c == null) return;
            c.onFieldChanged = handler;
            c.affectSymCounterparts = UI_Scene.None;
            c.suppressEditorShipModified = true;
        }

        /// <summary>Shows or hides a control; true if that changed (the window is rebuilt then).</summary>
        bool Show(string field, bool on)
        {
            BaseField f = Fields[field];
            if (f.guiActiveEditor == on) return false;
            f.guiActiveEditor = on;
            return true;
        }

        /// <summary>
        /// The window after each recalculation: length limits for the current diameters, node offsets (−1 is not offered
        /// at an end with s = 0, ТЗ А2 п. 3, КТ8) with the resulting size, the open heat steps only, controls that do
        /// not act with the link checkbox hidden (hand k when the neighbours give strength, the offset of an end with a
        /// neighbour), the checkbox's gain before it is on (ТЗ А4 п. 1), the totals line with the warnings (ТЗ А6 п. 3).
        /// The window is rebuilt only when a control appears or disappears or the heat steps change, never while a
        /// slider moves (the drag would break).
        /// </summary>
        void UpdateWindow()
        {
            if (!windowReady) return;
            AdapterModel m = Model;
            bool controls = HighLogic.LoadedSceneIsEditor && m != null && !inert;
            Link? link = CurrentLink;
            bool rebuild = false;
            rebuild |= Show(nameof(diameterTop), controls);
            rebuild |= Show(nameof(diameterBottom), controls);
            rebuild |= Show(nameof(length), controls);
            rebuild |= Show(nameof(strengthK), controls && !(link?.HasStrength ?? false));
            rebuild |= Show(nameof(uiNodeTop), controls && !(link != null && link.Value.NodeTop >= 0));
            rebuild |= Show(nameof(uiNodeBottom), controls && !(link != null && link.Value.NodeBottom >= 0));
            rebuild |= Show(nameof(heatStep), controls);
            rebuild |= Show(nameof(linkOn), controls);
            BaseEvent button = Events[nameof(SetDiametersByNeighbours)];
            if (button.guiActiveEditor != controls)
            {
                button.guiActiveEditor = controls;
                rebuild = true;
            }

            if (m == null || inert)
            {
                infoTotals = Localizer.Format("#UniAdapter_inert");
                if (rebuild) MonoUtilities.RefreshPartContextWindow(part);
                return;
            }

            AdapterMath.LengthRange(m, diameterTop, diameterBottom, out double lo, out double hi);
            Range(nameof(length), lo, hi, m.LStep);
            NodeControl(nameof(uiNodeTop), m, diameterTop, last.NodeTop);
            NodeControl(nameof(uiNodeBottom), m, diameterBottom, last.NodeBottom);
            uiNodeTop = nodeOffsetTop;
            uiNodeBottom = nodeOffsetBottom;

            List<string> steps = OpenHeatSteps(m);
            string key = string.Join(",", steps.ToArray());
            if (key != shownHeatSteps && Fields[nameof(heatStep)].uiControlEditor is UI_ChooseOption chooser)
            {
                chooser.options = steps.ToArray();
                chooser.display = steps.Select(h => HeatName(m, h)).ToArray();
                shownHeatSteps = key;
                rebuild = true;
            }

            if (Fields[nameof(linkOn)].uiControlEditor is UI_Toggle toggle)
                toggle.tipText = linkOn
                    ? Localizer.Format("#UniAdapter_link_without", Num(own.MassKg, "0.0"))
                    : Localizer.Format("#UniAdapter_link_gain", Num(linkGainKg, "0.0"));

            infoTotals = Totals(m);
            if (rebuild) MonoUtilities.RefreshPartContextWindow(part);
        }

        void NodeControl(string field, AdapterModel m, double d, int size)
        {
            Range(field, Math.Max(m.OffsetMin, m.NodeSizeMin - AdapterMath.NodeSizeByRule(m, d)), m.OffsetMax, 1);
            Fields[field].guiUnits = " " + Localizer.Format("#UniAdapter_node_size", size.ToString());
        }

        /// <summary>The heat steps the window offers: the first (ordinary) one always, another one when a material of
        /// it is open by the tree (ТЗ А5 п. 1, А6 п. 1). The tree not known yet — only the current step.</summary>
        List<string> OpenHeatSteps(AdapterModel m)
        {
            Func<string, bool> open = TechOpen();
            var steps = new List<string>();
            foreach (var h in m.HeatSteps)
                if (h.Key == heatStep ||
                    open != null && (h.Key == m.HeatSteps[0].Key || m.Materials.Any(x => x.Heat == h.Key && open(x.TechNode))))
                    steps.Add(h.Key);
            return steps;
        }

        /// <summary>Mass and cost; nodes and strength; heat and material; what sets the mass; then the warnings of the
        /// window, each also a line of KSP.log where it arises (length pulled, link, heat step reset).</summary>
        string Totals(AdapterModel m)
        {
            string strength = Math.Abs(last.BreakingForceKN - last.BreakingTorqueKN) < 0.05
                ? Num(last.BreakingForceKN, "0.#")
                : Num(last.BreakingForceKN, "0.#") + " / " + Num(last.BreakingTorqueKN, "0.#");
            string mat = Text("#UniAdapter_mat_" + material, material);
            if (!string.IsNullOrEmpty(materialFloor))
                mat += " " + Localizer.Format("#UniAdapter_floor", Text("#UniAdapter_mat_" + materialFloor, materialFloor));
            var lines = new List<string>
            {
                Localizer.Format("#UniAdapter_tot_mass", Num(last.MassKg, "0.0"), Num(last.Cost, "0")),
                Localizer.Format("#UniAdapter_tot_nodes", last.NodeTop.ToString(), last.NodeBottom.ToString(), strength),
                Localizer.Format("#UniAdapter_tot_heat", Num(last.MaxTemp, "0"), mat),
                Localizer.Format("#UniAdapter_tot_by", Localizer.Format("#UniAdapter_by_" + last.MassBy)),
            };
            if (lengthPulled) lines.Add(Warning(Localizer.Format("#UniAdapter_warn_pulled", Num(length, "0.0#"))));
            if (last.StrengthCapped) lines.Add(Warning(Localizer.Format("#UniAdapter_warn_capped")));
            if (last.NeighbourUnusual)
                lines.Add(Warning(Localizer.Format("#UniAdapter_warn_unusual", Num(last.LinkFactor, "0.0#"))));
            if (heatReset) lines.Add(Warning(Localizer.Format("#UniAdapter_warn_heatReset")));
            return string.Join("\n", lines.ToArray());
        }

        string HeatName(AdapterModel m, string id) =>
            Localizer.Format(Text("#UniAdapter_heat_" + id, id + " (<<1>> K)"), Num(m.HeatTemp(id), "0"));

        static string Warning(string text) => "<color=#ffa500>" + text + "</color>";

        static string Num(double v, string format) => KSPUtil.LocalizeNumber(v, format);

        /// <summary>The localized text of a tag, or the fallback when the tag is missing (a material added to the model
        /// without a text).</summary>
        static string Text(string tag, string fallback) =>
            Localizer.TryGetStringByTag(tag, out string s) ? s : fallback;

        /// <summary>The diameter one end takes for the button (ТЗ А6 п. 2), or null — nothing there, or nothing to
        /// take. A neighbour found is logged with what was taken from it.</summary>
        double? DiameterFrom(string id, AdapterModel m)
        {
            AttachNode node = part.FindAttachNode(id);
            Part other = node?.attachedPart;
            if (other == null) return null;
            string who = $"{other.partInfo?.name ?? other.name} {other.persistentId}";
            UniAdapter adapter = other.FindModuleImplementing<UniAdapter>();
            AttachNode theirs = other.FindAttachNodeByPart(part);
            if (adapter != null && !adapter.inert && (theirs?.id == "top" || theirs?.id == "bottom"))
            {
                double d = theirs.id == "top" ? adapter.diameterTop : adapter.diameterBottom;
                Debug.Log($"{Tag} {Who}: {id} end by the neighbouring adapter {who}: {d:0.####} m");
                return d;
            }
            string line = other.partInfo?.bulkheadProfiles ?? "";
            List<double> profiles = AdapterMath.Profiles(m, line, out bool otherProfiles);
            // A fairing's drag cube is the whole fairing — its shell, not the ring it stands on — and it appears only
            // once the fairing is built: the cube is not asked (todo/adapter-neighbours-fairing-tz.md). Its profiles
            // decide; only when they cannot (several, none of them our node's size: Bluedog's MOL and Gemini adapters)
            // the stock fairing's base diameter chooses among them. Not before: Bluedog's payload fairings (Titan IV,
            // Atlas V) have a base wider than the stage they stand on, and their one profile is the stage's.
            ProceduralFairingInfo fairing = FairingOf(other);
            double? gabarit = fairing.Module == null ? Gabarit(other, node) : null;
            int facing = theirs?.size ?? -1;
            double? taken = AdapterMath.DiameterByNeighbour(m, profiles, gabarit, facing, otherProfiles);
            string cube = fairing.Module != null ? $"not used ({fairing.Module})"
                : gabarit != null ? $"across {gabarit.Value:0.###} m" : "none";
            if (taken == null && fairing.BaseDiameter > 0)
            {
                taken = AdapterMath.DiameterByNeighbour(m, profiles, fairing.BaseDiameter, facing, otherProfiles);
                cube += $", by the fairing base {fairing.BaseDiameter:0.###} m";
            }
            Debug.Log($"{Tag} {Who}: {id} end by {who}: profiles [{line.Trim()}], its node " +
                      $"here {facing}, drag cube {cube} -> " +
                      $"{(taken != null ? taken.Value.ToString("0.####") + " m" : "nothing to take, end kept")}");
            return taken;
        }

        struct ProceduralFairingInfo
        {
            /// <summary>The fairing module's name, or null — the part has no fairing.</summary>
            public string Module;
            /// <summary>The stock fairing's base diameter (2 × baseRadius), m; 0 — not known (SimpleAdjustableFairings).</summary>
            public double BaseDiameter;
        }

        /// <summary>The neighbour's fairing: the stock ModuleProceduralFairing (and its subclasses), or
        /// SimpleAdjustableFairings' ModuleSimpleAdjustableFairing (Bluedog's fairings; another mod, found by the module
        /// name, its fields not read).</summary>
        static ProceduralFairingInfo FairingOf(Part other)
        {
            foreach (PartModule pm in other.Modules)
            {
                if (pm == null) continue;
                if (pm is ModuleProceduralFairing f)
                    return new ProceduralFairingInfo
                    {
                        Module = pm.moduleName,
                        BaseDiameter = AdapterMath.IsFinite(f.baseRadius) && f.baseRadius > 0 ? 2.0 * f.baseRadius : 0,
                    };
                if (pm.moduleName == "ModuleSimpleAdjustableFairing")
                    return new ProceduralFairingInfo { Module = pm.moduleName };
            }
            return new ProceduralFairingInfo();
        }

        /// <summary>The neighbour's drag cube size across our axis on this node, m: of the cube with the greatest
        /// weight, the larger of its two sizes across the cube axis nearest to our node's direction. Null — no cube.</summary>
        double? Gabarit(Part other, AttachNode node)
        {
            if (other.DragCubes == null || other.DragCubes.Cubes == null || other.DragCubes.Cubes.Count == 0) return null;
            DragCube cube = other.DragCubes.Cubes.Where(c => c != null).OrderByDescending(c => c.Weight).FirstOrDefault();
            if (cube == null) return null;
            Vector3 dir = other.partTransform.InverseTransformDirection(part.partTransform.TransformDirection(node.orientation));
            Vector3 size = cube.Size;
            float ax = Mathf.Abs(dir.x), ay = Mathf.Abs(dir.y), az = Mathf.Abs(dir.z);
            double across = ay >= ax && ay >= az ? Math.Max(size.x, size.z)
                : ax >= az ? Math.Max(size.y, size.z)
                : Math.Max(size.x, size.y);
            return across > 0 ? across : (double?)null;
        }

        // ------------------------------------------------------------------ the work

        /// <summary>Limits, evaluation, and everything written into the part. Loading: values out of limits are fixed
        /// and logged; an edit: a pulled length is logged as a warning of the window, and in the editor the neighbours
        /// move with the ends and the wall.</summary>
        void Recalculate(bool loading)
        {
            AdapterModel m = Model;
            if (m == null)
            {
                inert = true;
                massDelta = costDelta = 0;
                UpdateWindow();
                return;
            }
            inert = false;

            Shape before = CurrentShape();
            Shape s = AdapterMath.Normalize(m, before, out bool pulled);
            if (!loading) lengthPulled = pulled;
            if (!SameShape(before, s))
            {
                // Every correction is logged: the window's warnings are also lines in KSP.log (ТЗ «Общие правила»).
                if (loading)
                    Debug.LogWarning($"{Tag} {Who}: saved shape out of limits ({Describe(before)}), now {Describe(s)}");
                else if (pulled)
                    Debug.Log($"{Tag} {Who}: WARNING length pulled from {before.Length:0.###} to {s.Length:0.##} m " +
                              $"(limits for {s.DTop:0.###} -> {s.DBottom:0.###} m)");
                else
                    Debug.Log($"{Tag} {Who}: WARNING put into limits: {Describe(before)} -> {Describe(s)}");
                WriteShape(s);
            }

            Link? link = CurrentLink;
            Result r = AdapterMath.Evaluate(m, s, link);
            if (!(r.MassT > 0 && r.Cost > 0 && r.BreakingForceKN > 0 && r.BreakingTorqueKN > 0 && r.MaxTemp > 0) ||
                !AdapterMath.IsFinite(r.MassT) || !AdapterMath.IsFinite(r.Cost) ||
                !AdapterMath.IsFinite(r.BreakingForceKN) || !AdapterMath.IsFinite(r.BreakingTorqueKN))
            {
                // Should not happen after Normalize and a checked model; a NaN mass in flight would tear the vessel apart.
                Debug.LogError($"{Tag} {Who}: bad result for {Describe(s)}{DescribeLink(link)}: mass {r.MassT} t, " +
                               $"cost {r.Cost}, strength {r.BreakingForceKN}/{r.BreakingTorqueKN} kN, heat {r.MaxTemp} K " +
                               "— module inert");
                inert = true;
                massDelta = costDelta = 0;
                UpdateWindow();
                return;
            }
            last = r;
            own = link == null ? r : AdapterMath.Evaluate(m, s);
            part.breakingForce = (float)last.BreakingForceKN;
            part.breakingTorque = (float)last.BreakingTorqueKN;
            part.maxTemp = part.skinMaxTemp = last.MaxTemp;
            float half = (float)(s.Length / 2);
            if (!loading && HighLogic.LoadedSceneIsEditor)
            {
                // Before the nodes change: the stock mover compares the node's current and new originalPosition.
                MoveNodeNeighbour("top", half);
                MoveNodeNeighbour("bottom", -half);
                MoveSurfaceChildren(s);
            }
            SetNode("top", half, Vector3.up, last.NodeTop);
            SetNode("bottom", -half, Vector3.down, last.NodeBottom);
            BuildGeometry(s);

            // partInfo is null while the prefab itself is compiled: the config's mass and cost are the prefab's.
            Part prefab = part.partInfo?.partPrefab;
            massDelta = prefab != null ? (float)last.MassT - prefab.mass : 0f;
            costDelta = part.partInfo != null ? (float)last.Cost - part.partInfo.cost : 0f;
            UpdateWindow();
        }

        // ------------------------------------------------------------------ link checkbox (ТЗ А4)

        /// <summary>The copied values while the checkbox is on (they are saved: in flight neighbours change on
        /// decoupling, the adapter keeps what it was built with, ТЗ А4 п. 5).</summary>
        Link? CurrentLink => linkOn
            ? new Link
            {
                BreakingForce = linkBreakingForce, BreakingTorque = linkBreakingTorque,
                NodeTop = linkNodeTop, NodeBottom = linkNodeBottom,
            }
            : (Link?)null;

        /// <summary>Editor: the gain the window shows; with the checkbox on — copy the neighbours anew if they changed.</summary>
        void RefreshLink()
        {
            if (inert) return;
            Link fresh = ReadLink(out bool ready);
            if (!ready)
            {
                // a neighbouring adapter has not started yet (a copy just placed): its own values are not there
                linkDirty = true;
                return;
            }
            linkGainKg = AdapterMath.Evaluate(Model, CurrentShape(), fresh).MassKg - own.MassKg;
            if (linkOn && StoreLink(fresh))
            {
                Edited();
                LogLink();
            }
            else UpdateWindow();  // the gain the checkbox shows before it is on
        }

        /// <summary>The neighbours on both ends; <paramref name="ready"/> false — a neighbouring adapter has not
        /// started yet and its end was skipped.</summary>
        Link ReadLink(out bool ready)
        {
            bool readyTop = true, readyBottom = true;
            Link l = Link.From(ReadNeighbour("top", ref readyTop), ReadNeighbour("bottom", ref readyBottom));
            ready = readyTop && readyBottom;
            return l;
        }

        /// <summary>The part on this end (ТЗ А4 п. 2–3): its breakingForce and breakingTorque and the size of its node
        /// facing us; a neighbouring adapter gives its own values without its checkbox. Null — nothing on this end (or
        /// a neighbouring adapter not started yet: <paramref name="ready"/> false).</summary>
        Neighbour? ReadNeighbour(string id, ref bool ready)
        {
            Part other = part.FindAttachNode(id)?.attachedPart;
            if (other == null) return null;
            AttachNode theirs = other.FindAttachNodeByPart(part);
            if (theirs == null)
                ReportOnce($"{part.persistentId} {id} {other.persistentId} no node",
                    $"{Tag} {Who}: {other.partInfo?.name ?? other.name} {other.persistentId} on the {id} end has no " +
                    "attach node back to us — its node size not copied, the rule stays on this end");
            UniAdapter adapter = other.FindModuleImplementing<UniAdapter>();
            if (adapter != null)
            {
                // Never the adapter's part.breakingForce: that may be what it copied itself (ТЗ А4 п. 3).
                if (adapter.inert)
                {
                    ReportOnce($"{part.persistentId} {id} {other.persistentId} inert",
                        $"{Tag} {Who}: the neighbouring adapter {other.persistentId} on the {id} end is inert — " +
                        "nothing copied from it");
                    return new Neighbour { NodeSize = -1 };
                }
                if (!(adapter.own.MassKg > 0))
                {
                    ready = false;
                    return null;
                }
                return new Neighbour
                {
                    BreakingForce = adapter.own.BreakingForceKN,
                    BreakingTorque = adapter.own.BreakingTorqueKN,
                    NodeSize = theirs == null ? -1
                        : theirs.id == "top" ? adapter.own.NodeTop
                        : theirs.id == "bottom" ? adapter.own.NodeBottom
                        : theirs.size,
                };
            }
            return new Neighbour
            {
                BreakingForce = other.breakingForce,
                BreakingTorque = other.breakingTorque,
                NodeSize = theirs?.size ?? -1,
            };
        }

        /// <summary>Writes the copied values into the saved fields (cleared when null); true if they changed.</summary>
        bool StoreLink(Link? l)
        {
            float bf = l != null ? (float)l.Value.BreakingForce : 0f;
            float bt = l != null ? (float)l.Value.BreakingTorque : 0f;
            int top = l?.NodeTop ?? -1, bottom = l?.NodeBottom ?? -1;
            if (bf == linkBreakingForce && bt == linkBreakingTorque && top == linkNodeTop && bottom == linkNodeBottom)
                return false;
            linkBreakingForce = bf;
            linkBreakingTorque = bt;
            linkNodeTop = top;
            linkNodeBottom = bottom;
            return true;
        }

        /// <summary>What the checkbox took, and the window's warnings as lines of KSP.log (ТЗ А6 п. 3).</summary>
        void LogLink()
        {
            if (inert) return;
            if (!linkOn)
            {
                Debug.Log($"{Tag} {Who}: link off — hand setting, mass {last.MassKg:0.##} kg");
                return;
            }
            Debug.Log($"{Tag} {Who}: link{DescribeLink(CurrentLink)} -> k {last.K:0.###}, nodes {last.NodeTop}/" +
                      $"{last.NodeBottom}, strength {last.BreakingForceKN:0.#}/{last.BreakingTorqueKN:0.#} kN, mass " +
                      $"{last.MassKg:0.##} kg (without link {own.MassKg:0.##})");
            if (last.StrengthCapped)
                Debug.Log($"{Tag} {Who}: WARNING neighbour stronger than twice the ordinary — twice the ordinary taken " +
                          $"({last.BreakingForceKN:0.#} kN)");
            if (last.NeighbourUnusual)
                Debug.Log($"{Tag} {Who}: WARNING neighbour unusually strong — mass ×{last.LinkFactor:0.##} by the link");
        }

        // ------------------------------------------------------------------ material by the tech tree (ТЗ А5)

        /// <summary>Whether a tech node is open, or null when the tree is not known yet. Career and science without
        /// ResearchAndDevelopment.Instance — not known: the stock GetTechnologyState answers Available for any node then
        /// (AC:508456), and a new part on tier 1 would get the lightest composite. Sandbox, and the other modes without a
        /// tech tree (Making History missions, scenarios) — everything is open; otherwise the choice would wait forever
        /// and a part in flight would never be marked built.</summary>
        static Func<string, bool> TechOpen()
        {
            Game game = HighLogic.CurrentGame;
            if (game == null) return null;
            if (game.Mode != Game.Modes.CAREER && game.Mode != Game.Modes.SCIENCE_SANDBOX) return _ => true;
            if (ResearchAndDevelopment.Instance == null) return null;
            return node => ResearchAndDevelopment.GetTechnologyState(node) == RDTech.State.Available;
        }

        /// <summary>Heat step, material and floor by the current tree (fields only; the caller recalculates). A reset
        /// heat step is a warning of the window, a changed material an info line. The tree not known yet —
        /// <see cref="treePending"/>, Update retries; until then the saved material stays (Normalize keeps it in its
        /// step).</summary>
        void ChooseByTree()
        {
            AdapterModel m = Model;
            if (m == null) return;
            Func<string, bool> open = TechOpen();
            treePending = open == null;
            if (treePending) return;
            MaterialChoice c = AdapterMath.ChooseMaterial(m, heatStep, open);
            heatReset = c.HeatReset;
            if (c.HeatReset)
                Debug.Log($"{Tag} {Who}: WARNING heat step {heatStep} not open by the tech tree — reset to {c.Heat}");
            if (c.Material != material || c.Floor != (materialFloor ?? ""))
                Debug.Log($"{Tag} {Who}: material by the tech tree {material}{FloorText(materialFloor)} -> " +
                          $"{c.Material}{FloorText(c.Floor)}");
            heatStep = c.Heat;
            material = c.Material;
            materialFloor = c.Floor;
        }

        /// <summary>The tree has appeared: choose now and apply (editor — as an edit; flight — the part built from a
        /// craft file is marked built only now).</summary>
        void RetryTree()
        {
            bool flight = HighLogic.LoadedSceneIsFlight;
            if (!HighLogic.LoadedSceneIsEditor && !(flight && !built))
            {
                treePending = false;
                return;
            }
            ChooseByTree();
            if (treePending) return;
            if (flight)
            {
                Recalculate(loading: true);
                if (!inert) part.UpdateMass();
                built = true;
            }
            else Edited();
        }

        static string FloorText(string floor) => string.IsNullOrEmpty(floor) ? "" : $" (not lighter than {floor})";

        static string DescribeLink(Link? l) => l == null
            ? ""
            : $" [neighbours {l.Value.BreakingForce:0.#}/{l.Value.BreakingTorque:0.#} kN, nodes {l.Value.NodeTop}/" +
              $"{l.Value.NodeBottom}]";

        /// <summary>position and originalPosition, orientation and originalOrientation, size: in the editor Part.Start
        /// calls SetMirror, which writes position = originalPosition × mirror (ТЗ А2 п. 7). Node icon as
        /// ModulePartVariants.UpdateNode does it.</summary>
        void SetNode(string id, float y, Vector3 dir, int size)
        {
            AttachNode n = part.FindAttachNode(id);
            if (n == null)
            {
                ReportOnce(PartName + " node " + id, $"{Tag} {Who}: no attach node '{id}' in the part — nodes not set");
                return;
            }
            n.position = n.originalPosition = new Vector3(0f, y, 0f);
            n.orientation = n.originalOrientation = dir;
            n.size = size;
            if (n.icon != null)
            {
                n.icon.transform.localScale = Vector3.one * n.radius * (size != 0 ? size : 0.5f);
                n.icon.transform.up = part.transform.TransformDirection(n.orientation);
            }
        }

        /// <summary>The part on this node keeps sitting on it: the stock ModulePartVariants.UpdatePartPosition moves a
        /// child, or moves this part when the node holds its parent or the root (ТЗ А3 п. 4). In the editor children are
        /// transform children, so whatever hangs below moves along.</summary>
        void MoveNodeNeighbour(string id, float y)
        {
            AttachNode n = part.FindAttachNode(id);
            if (n == null || n.attachedPart == null) return;
            var target = new AttachNode { originalPosition = new Vector3(0f, y, 0f) };
            if (target.originalPosition == n.originalPosition) return;
            Part other = n.attachedPart;
            Vector3 selfBefore = part.transform.localPosition, otherBefore = other.transform.localPosition;
            ModulePartVariants.UpdatePartPosition(n, target);
            // whichever of the two moved relative to its parent carries its attach point along
            ShiftAttachPoint(part, part.transform.localPosition - selfBefore);
            ShiftAttachPoint(other, other.transform.localPosition - otherBefore);
        }

        /// <summary>The editor's offset tool keeps a part's attach point (attPos0, its parent's coordinates) and the
        /// offset from it (attPos); "reset" puts the part back to attPos0. A part moved with the adapter gets its attach
        /// point moved by as much, so the player's offset stays and reset does not send it to where it was before the
        /// change (stock ModulePartVariants leaves it behind).</summary>
        static void ShiftAttachPoint(Part p, Vector3 localShift)
        {
            if (localShift != Vector3.zero) p.attPos0 += localShift;
        }

        /// <summary>Parts attached to the wall keep their place on it: same share of the length, same distance from the
        /// wall (ТЗ А3 п. 4).</summary>
        void MoveSurfaceChildren(Shape s)
        {
            if (!hasGeometry) return;
            foreach (Part child in part.children)
            {
                if (child == null || child.attachMode != AttachModes.SRF_ATTACH || child.srfAttachNode == null ||
                    child.srfAttachNode.attachedPart != part)
                    continue;
                Vector3 local = part.transform.InverseTransformPoint(
                    child.transform.TransformPoint(child.srfAttachNode.position));
                double x = local.x, y = local.y, z = local.z;
                AdapterGeometry.MoveWithWall(ref x, ref y, ref z, geoTop, geoBottom, geoLength, s.DTop, s.DBottom,
                    s.Length);
                Vector3 shift = new Vector3((float)x, (float)y, (float)z) - local;
                Vector3 before = child.transform.localPosition;
                child.transform.Translate(part.transform.TransformVector(shift), Space.World);
                ShiftAttachPoint(child, child.transform.localPosition - before);
            }
        }

        // ------------------------------------------------------------------ geometry (ТЗ А3 п. 1–2)

        /// <summary>Finds the placeholder's mesh object and the collider objects under "model", creating the colliders
        /// the first time (the prefab's OnLoad; instances are clones and find them). Objects are never re-created,
        /// only their meshes change.</summary>
        bool FindGeometry()
        {
            if (shellFilter != null && colliders != null) return true;
            modelRoot = part.transform.Find("model");
            if (modelRoot == null)
            {
                ReportOnce(PartName + " model", $"{Tag} {Who}: no 'model' transform — mesh and colliders not built, the part has NO collider");
                return false;
            }
            foreach (MeshFilter f in modelRoot.GetComponentsInChildren<MeshFilter>(true))
                if (f.gameObject.name != CapsName)
                {
                    shellFilter = f;
                    break;
                }
            if (shellFilter == null)
            {
                ReportOnce(PartName + " mesh", $"{Tag} {Who}: no mesh in the model — mesh and colliders not built, the part has NO collider");
                return false;
            }
            // The .dae loader puts the placeholder's lowest point at the origin and MODEL position moves it back
            // (gen_config.py, dae_text); our mesh is centred on the part, so the object goes to the model's origin.
            shellFilter.transform.localPosition = Vector3.zero;
            shellFilter.transform.localRotation = Quaternion.identity;
            var shellRenderer = shellFilter.GetComponent<MeshRenderer>();
            if (shellRenderer != null && ShellMaterial != null) shellRenderer.sharedMaterial = ShellMaterial;

            colliders = new MeshCollider[AdapterGeometry.ColliderPieces];
            for (int i = 0; i < colliders.Length; i++)
            {
                string name = ColliderName + i.ToString("00");
                Transform t = modelRoot.Find(name);
                if (t == null)
                {
                    var go = new GameObject(name) { layer = shellFilter.gameObject.layer };
                    go.transform.SetParent(modelRoot, false);
                    t = go.transform;
                }
                MeshCollider c = t.GetComponent<MeshCollider>();
                if (c == null) c = t.gameObject.AddComponent<MeshCollider>();
                c.convex = true;
                colliders[i] = c;
            }
            return true;
        }

        /// <summary>A plain light grey KSP shader material, shared by all adapters (own look, no textures of others).</summary>
        static Material ShellMaterial
        {
            get
            {
                if (shellMaterial != null) return shellMaterial;
                Shader shader = Shader.Find("KSP/Specular");
                if (shader == null) shader = Shader.Find("KSP/Diffuse");
                if (shader == null)
                {
                    ReportOnce("shader", $"{Tag} no KSP shader found — the placeholder's material stays");
                    return null;
                }
                shellMaterial = new Material(shader) { name = "UniAdapterShell", color = new Color(0.78f, 0.78f, 0.8f) };
                // Without a texture the KSP shaders take their default "gray" one: the colour would show at half (0.39).
                if (shellMaterial.HasProperty("_MainTex")) shellMaterial.SetTexture("_MainTex", Texture2D.whiteTexture);
                if (shellMaterial.HasProperty("_SpecColor")) shellMaterial.SetColor("_SpecColor", new Color(0.3f, 0.3f, 0.3f));
                if (shellMaterial.HasProperty("_Shininess")) shellMaterial.SetFloat("_Shininess", 0.3f);
                return shellMaterial;
            }
        }

        /// <summary>New meshes of this part for the shape (the old own ones are destroyed; a clone's shared ones are
        /// left alone): the visible shell and the collider pieces. Then the drag cubes are due.</summary>
        void BuildGeometry(Shape s)
        {
            if (hasGeometry && geoTop == s.DTop && geoBottom == s.DBottom && geoLength == s.Length) return;
            if (!FindGeometry()) return;

            Mesh oldShell = shellMesh;
            shellMesh = ToMesh(AdapterGeometry.Shell(s.DTop, s.DBottom, s.Length), "UniAdapterShell");
            shellFilter.sharedMesh = shellMesh;
            if (oldShell != null) Destroy(oldShell);

            List<float[]> pieces = AdapterGeometry.ColliderVertices(s.DTop, s.DBottom, s.Length);
            Mesh[] oldColliders = colliderMeshes;
            colliderMeshes = new Mesh[colliders.Length];
            for (int i = 0; i < colliders.Length; i++)
            {
                var mesh = new Mesh { name = ColliderName + i.ToString("00") };
                mesh.vertices = ToVectors(pieces[i]);
                mesh.triangles = AdapterGeometry.ColliderTriangles;
                mesh.RecalculateBounds();
                colliderMeshes[i] = mesh;
                colliders[i].sharedMesh = null;  // re-cook the convex hull
                colliders[i].sharedMesh = mesh;
            }
            if (oldColliders != null)
                foreach (Mesh m in oldColliders)
                    if (m != null) Destroy(m);

            hasGeometry = true;
            geoTop = s.DTop;
            geoBottom = s.DBottom;
            geoLength = s.Length;
            MarkDragDirty();
        }

        static Mesh ToMesh(MeshData d, string name)
        {
            var mesh = new Mesh { name = name };
            mesh.vertices = ToVectors(d.Positions.ToArray());
            mesh.normals = ToVectors(d.Normals.ToArray());
            var uv = new Vector2[d.VertexCount];
            for (int i = 0; i < uv.Length; i++) uv[i] = new Vector2(d.Uvs[2 * i], d.Uvs[2 * i + 1]);
            mesh.uv = uv;
            mesh.triangles = d.Triangles.ToArray();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Vector3[] ToVectors(float[] xyz)
        {
            var v = new Vector3[xyz.Length / 3];
            for (int i = 0; i < v.Length; i++) v[i] = new Vector3(xyz[3 * i], xyz[3 * i + 1], xyz[3 * i + 2]);
            return v;
        }

        // ------------------------------------------------------------------ drag cubes (ТЗ А3 п. 3)

        void MarkDragDirty()
        {
            dragDirty = true;
            dragDirtySince = Time.realtimeSinceStartup;
        }

        /// <summary>
        /// Two cubes from the part's own mesh: "open" as it is (a hollow wall, ends open) and "closed" with temporary
        /// caps on the ends (made just for the render, then destroyed: never seen, never a collider). Then the weights
        /// by how much the neighbours cover the ends. Each render clones the part (DragCubeSystem.RenderProceduralDragCube),
        /// so only once after a change, never as the stock procedural mode on a timer.
        /// </summary>
        void RenderDragCubes()
        {
            dragDirty = false;
            if (inert || !hasGeometry || DragCubeSystem.Instance == null || modelRoot == null) return;

            DragCube open, closed;
            try
            {
                open = DragCubeSystem.Instance.RenderProceduralDragCube(part);
                Mesh capsMesh = ToMesh(AdapterGeometry.Caps(geoTop, geoBottom, geoLength), CapsName);
                var caps = new GameObject(CapsName) { layer = shellFilter.gameObject.layer };
                try
                {
                    caps.transform.SetParent(modelRoot, false);
                    caps.AddComponent<MeshFilter>().sharedMesh = capsMesh;
                    var shellRenderer = shellFilter.GetComponent<MeshRenderer>();
                    caps.AddComponent<MeshRenderer>().sharedMaterial =
                        shellRenderer != null ? shellRenderer.sharedMaterial : null;
                    part.ResetModelMeshRenderersCache();
                    closed = DragCubeSystem.Instance.RenderProceduralDragCube(part);
                }
                finally
                {
                    DestroyImmediate(caps);
                    DestroyImmediate(capsMesh);
                    part.ResetModelMeshRenderersCache();
                }
            }
            catch (Exception e)
            {
                // Not retried (each attempt clones the part): the part keeps its previous cubes until the next change.
                Debug.LogError($"{Tag} {Who}: drag cube render failed for {geoTop:0.###} -> {geoBottom:0.###} x " +
                               $"{geoLength:0.###} m — previous drag cubes kept: {e}");
                return;
            }
            if (open == null || closed == null)
            {
                Debug.LogError($"{Tag} {Who}: drag cube render returned nothing — previous drag cubes kept");
                return;
            }
            dragRenders += 2;

            open.Name = CubeOpen;
            closed.Name = CubeClosed;
            bool procedural = part.DragCubes.Procedural;
            part.DragCubes.ClearCubes();
            part.DragCubes.Cubes.Add(open);
            part.DragCubes.Cubes.Add(closed);
            part.DragCubes.Procedural = procedural;
            part.DragCubes.ResetCubeWeights();
            ApplyCover();
            part.DragCubes.ForceUpdate(weights: true, occlusion: true);
            // A neighbouring adapter that took its cover before this render saw our old (prefab or previous) cubes:
            // two adapters in a row would otherwise stay open until the next change of the vessel.
            foreach (string id in new[] { "top", "bottom" })
            {
                Part other = part.FindAttachNode(id)?.attachedPart;
                UniAdapter neighbour = other != null ? other.FindModuleImplementing<UniAdapter>() : null;
                if (neighbour != null && neighbour != this) neighbour.ApplyCover();
            }
        }

        /// <summary>Weights of the two cubes by the share of the ends the neighbours cover (Core CoverFraction).</summary>
        void ApplyCover()
        {
            if (inert || part.DragCubes == null || FindCube(part, CubeOpen) == null) return;
            cover = AdapterGeometry.CoverFraction(NeighbourArea("top"), NeighbourArea("bottom"), diameterTop,
                diameterBottom);
            part.DragCubes.SetCubeWeight(CubeOpen, (float)(1 - cover));
            part.DragCubes.SetCubeWeight(CubeClosed, (float)cover);
        }

        /// <summary>The neighbour's drag-cube area facing this end, m² (the same face projection as the stock occlusion,
        /// DragCubeList.SetPartOcclusion; our nodes never set overrideDragArea, so that branch of the stock code does not
        /// apply), or null: no neighbour, or one without a drag cube.</summary>
        double? NeighbourArea(string id)
        {
            AttachNode n = part.FindAttachNode(id);
            Part other = n?.attachedPart;
            if (other == null || other.dragModel != Part.DragModel.CUBE || other.DragCubes == null ||
                other.DragCubes.None)
                return null;
            float[] areas = FacingAreas(other);
            if (areas == null) return null;
            Vector3 dir = Quaternion.Inverse(other.partTransform.rotation) * part.partTransform.rotation *
                          n.orientation.normalized;
            return other.DragCubes.GetCubeAreaDir(-dir, areas);
        }

        /// <summary>
        /// The neighbour's areas by face, from its cubes and weights (not its WeightedArea: that is filled by the
        /// physics frame and may still be empty right after loading). A procedural neighbour keeps its cube outside the
        /// list (DragCubeList.SetDragWeights_Procedural), so its WeightedArea is used. A neighbouring adapter counts with its closed
        /// cube: otherwise two adapters in a row would each see the other's open end and both stay open.
        /// </summary>
        static float[] FacingAreas(Part other)
        {
            if (other.DragCubes.Procedural) return other.DragCubes.WeightedArea;
            DragCube closed = FindCube(other, CubeClosed);
            if (closed != null) return closed.Area;
            var sum = new float[6];
            float weights = 0;
            foreach (DragCube c in other.DragCubes.Cubes)
            {
                if (c == null || c.Weight == 0f) continue;
                weights += c.Weight;
                for (int i = 0; i < 6; i++) sum[i] += c.Area[i] * c.Weight;
            }
            if (weights == 0f) return null;
            for (int i = 0; i < 6; i++) sum[i] /= weights;
            return sum;
        }

        static DragCube FindCube(Part p, string name)
        {
            foreach (DragCube c in p.DragCubes.Cubes)
                if (c != null && c.Name == name) return c;
            return null;
        }

        // ------------------------------------------------------------------ shape fields

        Shape CurrentShape() => new Shape
        {
            DTop = diameterTop, DBottom = diameterBottom, Length = length, K = strengthK,
            OffsetTop = nodeOffsetTop, OffsetBottom = nodeOffsetBottom, Heat = heatStep, Material = material,
            Floor = materialFloor ?? "",
        };

        void WriteShape(Shape s)
        {
            diameterTop = (float)s.DTop;
            diameterBottom = (float)s.DBottom;
            length = (float)s.Length;
            strengthK = (float)s.K;
            nodeOffsetTop = s.OffsetTop;
            nodeOffsetBottom = s.OffsetBottom;
            heatStep = s.Heat;
            material = s.Material;
            materialFloor = s.Floor;
        }

        // Fields are float: compare at float precision, or every load would "fix" 2.5f vs 2.5.
        static bool SameShape(Shape a, Shape b) =>
            (float)a.DTop == (float)b.DTop && (float)a.DBottom == (float)b.DBottom &&
            (float)a.Length == (float)b.Length && (float)a.K == (float)b.K &&
            a.OffsetTop == b.OffsetTop && a.OffsetBottom == b.OffsetBottom &&
            a.Heat == b.Heat && a.Material == b.Material && a.Floor == b.Floor;

        static string Describe(Shape s) =>
            $"{s.DTop:0.###} -> {s.DBottom:0.###} x {s.Length:0.###} m, k {s.K:0.##}, nodes {s.OffsetTop:+0;-0;0}/" +
            $"{s.OffsetBottom:+0;-0;0}, {s.Material}{FloorText(s.Floor)}, {s.Heat}";

        string PartName => part.partInfo?.name ?? part.name;
        string Who => $"{PartName} {part.persistentId}";

        // ------------------------------------------------------------------ model

        AdapterModel Model
        {
            get
            {
                if (model != null) return model;
                string name = part.partInfo?.name;
                if (name == null)
                {
                    // Normal only for the prefab's OnLoad, and then its node has the model; reaching here means the
                    // part config lost its MATERIAL nodes (a patch?) or the game calls us earlier than we know.
                    ReportOnce(part.name + " no partInfo", $"{Tag} {part.name}: no partInfo and no model in the " +
                               "loaded node — module inert for now");
                    return null;
                }
                if (models.TryGetValue(name, out model)) return model;
                ConfigNode found = null;
                foreach (ConfigNode n in part.partInfo.partConfig?.GetNodes("MODULE") ?? new ConfigNode[0])
                    if (n.GetValue("name") == nameof(UniAdapter)) found = n;
                if (found == null)
                {
                    ReportOnce(name, $"{Tag} {name}: no MODULE {{ name = UniAdapter }} in the part config — module inert");
                    return null;
                }
                return model = ParseModel(found, name);
            }
        }

        static AdapterModel ParseModel(ConfigNode node, string partName)
        {
            try
            {
                AdapterModel m = AdapterModel.Parse(ToRaw(node));
                models[partName] = m;
                return m;
            }
            catch (FormatException e)
            {
                models.Remove(partName);  // after a database reload instances must not keep the old model
                ReportOnce(partName, $"{Tag} {partName}: {e.Message} — module inert (run tools/gen_config.py)");
                return null;
            }
        }

        static RawNode ToRaw(ConfigNode node)
        {
            var raw = new RawNode();
            foreach (ConfigNode.Value v in node.values)
                raw.Values.Add(new KeyValuePair<string, string>(v.name, v.value));
            foreach (ConfigNode child in node.nodes)
                raw.Nodes.Add(new KeyValuePair<string, RawNode>(child.name, ToRaw(child)));
            return raw;
        }

        static void ReportOnce(string key, string text)
        {
            if (reported.Add(key)) Debug.LogError(text);
        }
    }
}

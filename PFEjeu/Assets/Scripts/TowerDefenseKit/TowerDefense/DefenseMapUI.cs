using System;
using System.Collections.Generic;
using System.Linq;
using Core.BarracksSystem;
using Core.InventorySystem;
using Core.Village;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static Core.PauseMenu.PauseUiKit;
using Stat = Core.StatsSystem.EnumStats.StatTypes;

namespace Core.TowerDefense
{
    /// <summary>Defense-map roster, contextual radial actions and hero transfers.</summary>
    [DisallowMultipleComponent]
    public sealed class DefenseMapUI : MonoBehaviour
    {
        private VillageViewController _view;
        private DefenseConstructionUI _construction;
        private VillageManager _village;
        private HeroRoster _roster;
        private RectTransform _root, _list, _radial, _tooltip, _ghost;
        private TMP_Text _details, _message, _ghostLabel;
        private DefenseBuildSlot _selected;
        private heros _dragged;
        private int _rosterHash;
        private float _nextRefresh;
        private readonly DefenseConstructionPreview _preview = new();
        private readonly Dictionary<DefenseBuildSlot, RectTransform> _badges = new();
        private readonly Dictionary<DefenseBuildSlot, string> _badgeKeys = new();
        private readonly List<Func<bool>> _refreshActions = new();
        private bool _demolitionPending;
        public bool IsVisible => _root != null && _root.gameObject.activeSelf;
        public bool IsRadialOpen => _radial != null && _radial.gameObject.activeSelf;
        public heros DraggedHero => _dragged;

        public void Initialize(VillageViewController view)
        {
            if (_root != null) return;
            _view = view;
            _construction = FindObjectsByType<DefenseConstructionUI>().FirstOrDefault(c => c.gameObject.scene == gameObject.scene);
            _village = FindObjectsByType<VillageManager>().FirstOrDefault(c => c.gameObject.scene == gameObject.scene);
            _roster = FindObjectsByType<HeroRoster>().FirstOrDefault(c => c.gameObject.scene == gameObject.scene);
            BuildUI();
            _view.OnMapAreaChanged += Close;
            _view.OnExitedVillageView += Close;
            _view.OnMapSelectionChanging += Close;
        }

        public static bool TryOpen(VillageViewController view, DefenseBuildSlot slot)
        {
            var ui = view.GetComponent<DefenseMapUI>();
            if (ui == null || ui._construction == null || !slot.BelongsTo(ui._construction)) return false;
            ui.Open(slot); return true;
        }
        public static bool TryOpen(VillageViewController view, Building building)
        {
            var ui = view.GetComponent<DefenseMapUI>();
            if (ui == null || (!building.GetComponent<Tower>() && !building.GetComponent<Barracks>())) return false;
            var slot = ui.Slots().FirstOrDefault(s => s.Occupant == building.gameObject);
            return slot != null && TryOpen(view, slot);
        }

        private IEnumerable<DefenseBuildSlot> Slots() => FindObjectsByType<DefenseBuildSlot>()
            .Where(s => s.gameObject.scene == gameObject.scene && s.BelongsTo(_construction));

        private void BuildUI()
        {
            var go = new GameObject("DefenseMapUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, gameObject.scene);
            var canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 560;
            var scaler = go.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920,1080); scaler.matchWidthOrHeight = .5f;
            _root = (RectTransform)go.transform;
            var panel = NewImage("HeroRosterPanel", _root, Card, 16);
            Anchor(panel.rectTransform, new Vector2(0, .5f), new Vector2(0,.5f), new Vector2(24,0), new Vector2(322,780));
            var title = NewText("Title", panel.transform, "HÉROS", 29, Accent, TextAlignmentOptions.Left, FontStyles.Bold);
            Anchor(title.rectTransform, new Vector2(0,1),new Vector2(0,1),new Vector2(18,-16),new Vector2(286,40));
            var hint = NewText("Hint",panel.transform,"Glisse un héros vers une défense",16,TextMuted);
            Anchor(hint.rectTransform,new Vector2(0,1),new Vector2(0,1),new Vector2(18,-60),new Vector2(290,28));
            _list = NewScroll(panel.transform,"Heroes",8,new RectOffset(8,8,8,8),out var scroll);
            var scrollRect = (RectTransform)scroll.transform;
            scrollRect.anchorMin=Vector2.zero;scrollRect.anchorMax=Vector2.one;scrollRect.offsetMin=new Vector2(10,16);scrollRect.offsetMax=new Vector2(-10,-100);
            _radial=NewRect("RadialActions",_root);Anchor(_radial,new Vector2(.5f,.5f),new Vector2(.5f,.5f),Vector2.zero,new Vector2(580,450));
            _tooltip=NewImage("StatsTooltip",_root,Card,14).rectTransform;
            Anchor(_tooltip,new Vector2(0,1),new Vector2(0,1),new Vector2(364,-156),new Vector2(330,214));
            _details=NewText("Stats",_tooltip,"",19,TextMain);Stretch(_details.rectTransform);_details.rectTransform.offsetMin=new Vector2(17,12);_details.rectTransform.offsetMax=new Vector2(-17,-12);_details.textWrappingMode=TextWrappingModes.Normal;
            _tooltip.GetComponent<Image>().raycastTarget=false;_details.raycastTarget=false;
            _message=NewText("DefenseMapFeedback",_root,"",20,Accent,TextAlignmentOptions.Center);
            Anchor(_message.rectTransform,new Vector2(.5f,0),new Vector2(.5f,0),new Vector2(100,25),new Vector2(1050,50));
            _ghost=NewImage("DraggedHero",_root,CardRaised,12).rectTransform;_ghost.GetComponent<Image>().raycastTarget=false;
            Anchor(_ghost,new Vector2(.5f,.5f),new Vector2(.5f,.5f),Vector2.zero,new Vector2(220,52));
            _ghostLabel=NewText("Label",_ghost,"",20,Accent,TextAlignmentOptions.Center);Stretch(_ghostLabel.rectTransform);_ghostLabel.raycastTarget=false;
            _ghost.gameObject.AddComponent<CanvasGroup>().blocksRaycasts=false;
            _ghost.gameObject.SetActive(false);_tooltip.gameObject.SetActive(false);_radial.gameObject.SetActive(false);_root.gameObject.SetActive(false);
            Core.UiNavigationScope.Register(_radial,Close,this,()=>IsRadialOpen);
        }

        private void LateUpdate()
        {
            if (_root == null || _view == null) return;
            bool show=_view.IsInVillageView&&_view.IsDefenseMap;
            if (!show && IsVisible) { Close(); EndDrag(null); }
            _root.gameObject.SetActive(show);if(!show)return;
            if (Core.UiCloseKeys.Pressed(-1,this) && IsRadialOpen) Close();
            if (_selected != null && IsRadialOpen) PlaceRadial();
            foreach(var refresh in _refreshActions)refresh();
            if(Time.unscaledTime>=_nextRefresh)
            {
                _nextRefresh=Time.unscaledTime+.2f;
                int hash=17;
                if(_roster!=null)foreach(var hero in _roster.Heroes)if(hero)hash=unchecked(hash*31+hero.GetEntityId().GetHashCode()+hero.Level*7+hero.Experience+ (hero.DefenseAssignment?hero.DefenseAssignment.GetEntityId().GetHashCode():0)+(hero.IsOnExpedition?199:0));
                if(hash!=_rosterHash&&_dragged==null){_rosterHash=hash;RefreshRoster();}
                RefreshBadges();
            }
            foreach(var pair in _badges)
            {
                if(!pair.Key)continue;var point=_view.MapCamera.WorldToScreenPoint(pair.Key.BuildAnchor.position+Vector3.up*2);
                pair.Value.gameObject.SetActive(pair.Key.IsOccupied&&point.z>0&&point.x>350*_root.GetComponent<Canvas>().scaleFactor&&point.x<Screen.width&&point.y>0&&point.y<Screen.height);
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_root,point,null,out var p);pair.Value.anchoredPosition=p+new Vector2(0,56);
                var compatible=_dragged!=null&&CanDrop(_dragged,pair.Key);
                pair.Value.GetComponent<Image>().color=compatible?new Color(.14f,.38f,.25f,.98f):CardRaised;
            }
        }

        private void RefreshRoster()
        {
            foreach(Transform child in _list){child.gameObject.SetActive(false);Destroy(child.gameObject);}
            if(_roster==null)return;
            foreach(bool expedition in new[]{false,true})
            {
                var heading=NewText("Group",_list,expedition?"EXPÉDITION":"DÉFENSE",19,Accent,TextAlignmentOptions.Left,FontStyles.Bold);Layout(heading.gameObject,height:30);
                var heroes=_roster.Heroes.Where(h=>h&&h.IsOnExpedition==expedition).OrderBy(h=>h.HasAssignment).ThenBy(h=>h.HeroName).ToArray();
                if(heroes.Length==0){var empty=NewText("Empty",_list,expedition?"Aucun héros en mission":"Aucun héros recruté",17,TextMuted);Layout(empty.gameObject,height:32);}
                foreach(var hero in heroes)
                {
                    var row=NewImage("Hero_"+hero.HeroName,_list,CardRaised,10);Layout(row.gameObject,height:92);
                    AddHeroIcon(row.transform,hero,new Vector2(27,0),new Vector2(0,.5f),40);
                    var name=NewText("HeroName",row.transform,hero.HeroName+"  ·  niv. "+hero.Level,19,TextMain,TextAlignmentOptions.Left,FontStyles.Bold);
                    Anchor(name.rectTransform,new Vector2(0,1),new Vector2(0,1),new Vector2(54,-10),new Vector2(220,26));
                    var status=NewText("Assignment",row.transform,Assignment(hero),16,hero.HasAssignment?TextMuted:Good);
                    Anchor(status.rectTransform,new Vector2(0,1),new Vector2(0,1),new Vector2(54,-39),new Vector2(222,24));
                    var track=NewImage("XPTrack",row.transform,Card,3);Anchor(track.rectTransform,new Vector2(0,0),new Vector2(0,0),new Vector2(54,12),new Vector2(218,5));
                    var fill=NewImage("XP",track.transform,Accent,3);fill.raycastTarget=false;
                    Anchor(fill.rectTransform,Vector2.zero,Vector2.zero,Vector2.zero,new Vector2(218*(hero.IsMaxLevel?1:hero.Experience/(float)hero.ExperienceToNextLevel),5));
                    var events=row.gameObject.AddComponent<DefenseMapPointer>();events.owner=this;events.hero=hero;
                }
            }
        }
        private string Assignment(heros hero)
        {
            if(hero.IsOnExpedition)return hero.ExpeditionName??"En expédition";
            if(!hero.DefenseAssignment)return "Disponible";
            var slot=Slots().FirstOrDefault(s=>s.Occupant==hero.DefenseAssignment.gameObject);
            return slot?slot.name.Replace("DefenseSlot_","Emplacement ").Replace("TowerSlot_","Emplacement "):hero.DefenseAssignment.name;
        }
        private void AddHeroIcon(Transform parent,heros hero,Vector2 pos,Vector2 anchor,float size)
        {
            var icon=new GameObject("ClassIcon",typeof(RectTransform),typeof(RawImage)).GetComponent<RawImage>();icon.transform.SetParent(parent,false);icon.texture=Resources.Load<Texture2D>("HeroClasses/"+hero.Classe);icon.raycastTarget=false;
            Anchor(icon.rectTransform,anchor,new Vector2(.5f,.5f),pos,new Vector2(size,size));
        }
        private void RefreshBadges()
        {
            var current=Slots().ToArray();
            foreach(var stale in _badges.Keys.Where(s=>!s||!current.Contains(s)).ToArray()){Destroy(_badges[stale].gameObject);_badges.Remove(stale);_badgeKeys.Remove(stale);}
            foreach(var slot in current)
            {
                var hero=slot.IsOccupied?(slot.Occupant.GetComponent<TowerHeroStation>()?.AssignedHero??slot.Occupant.GetComponent<Barracks>()?.AssignedHero):null;
                string key=slot.IsOccupied?(hero?hero.GetEntityId().ToString():"empty"):"vacant";
                if(_badges.ContainsKey(slot)&&_badgeKeys[slot]==key)continue;
                if(_badges.TryGetValue(slot,out var old)){old.gameObject.SetActive(false);Destroy(old.gameObject);}
                var badge=NewImage("MapHero_"+slot.name,_root,CardRaised,12).rectTransform;Anchor(badge,new Vector2(.5f,.5f),new Vector2(.5f,.5f),Vector2.zero,new Vector2(172,42));
                badge.SetAsFirstSibling();
                var text=NewText("Name",badge,hero?hero.HeroName:slot.IsOccupied?"Affecter un héros":"",17,hero?TextMain:TextMuted,TextAlignmentOptions.Center);Stretch(text.rectTransform);text.raycastTarget=false;
                if(hero){AddHeroIcon(badge,hero,new Vector2(20,0),new Vector2(0,.5f),30);text.rectTransform.offsetMin=new Vector2(38,0);}
                var pointer=badge.gameObject.AddComponent<DefenseMapPointer>();pointer.owner=this;pointer.hero=hero;pointer.slot=slot;
                _badges[slot]=badge;_badgeKeys[slot]=key;
            }
        }

        public bool CanDrop(heros hero,DefenseBuildSlot slot)
        {
            if(!hero||!slot||!slot.IsOccupied||!_construction.CanBuildNow||hero.IsOnExpedition&&!hero.IsExpeditionPending)return false;
            var tower=slot.Occupant.GetComponent<TowerHeroStation>();
            if(tower)return tower.CanReceiveHero(hero);
            return slot.Occupant.GetComponent<Barracks>()&&hero.Family==HeroFamily.Barracks&&hero.AssignedTower==null;
        }
        public bool DropHero(heros hero,DefenseBuildSlot slot)
        {
            if(!CanDrop(hero,slot))return false;
            var tower=slot.Occupant.GetComponent<TowerHeroStation>();
            bool done=tower?tower.TransferHero(hero):slot.Occupant.GetComponent<Barracks>().AssignHero(hero,true);
            _message.text=done?hero.HeroName+" affecté à "+slot.name:"Affectation impossible.";_rosterHash=0;return done;
        }
        public void BeginDrag(heros hero)
        {
            if(!hero||!_construction.CanBuildNow||hero.IsOnExpedition&&!hero.IsExpeditionPending)return;
            Close();_dragged=hero;_ghostLabel.text=hero.HeroName;_ghost.gameObject.SetActive(true);_message.text="Dépose le héros sur une défense en surbrillance";_ghost.SetAsLastSibling();
        }
        public void Drag(Vector2 screen){if(!_dragged)return;RectTransformUtility.ScreenPointToLocalPointInRectangle(_root,screen,null,out var p);_ghost.anchoredPosition=p+new Vector2(90,20);}
        public void EndDrag(Vector2? screen)
        {
            if(_dragged&&screen.HasValue&&screen.Value.x>350*_root.GetComponent<Canvas>().scaleFactor)
            {
                var slot=Slots().Where(s=>CanDrop(_dragged,s)).OrderBy(s=>Vector2.Distance(_view.MapCamera.WorldToScreenPoint(s.BuildAnchor.position),screen.Value)).FirstOrDefault();
                if(slot&&Vector2.Distance(_view.MapCamera.WorldToScreenPoint(slot.BuildAnchor.position),screen.Value)<110*_root.GetComponent<Canvas>().scaleFactor)DropHero(_dragged,slot);
                else _message.text="Déplacement annulé : aucune défense compatible à cet endroit.";
            }
            _dragged=null;if(_ghost)_ghost.gameObject.SetActive(false);_preview.Clear();_tooltip.gameObject.SetActive(false);_rosterHash=0;
        }
        public void Hover(heros hero,DefenseBuildSlot slot)
        {
            if(_dragged&&slot&&!CanDrop(_dragged,slot)){_preview.Clear();ShowDetails("DÉFENSE INCOMPATIBLE\nChoisis une défense de la famille du héros.");return;}
            if(slot&&slot.IsOccupied)
            {
                var tower=slot.Occupant.GetComponent<TowerHeroStation>();var altar=slot.Occupant.GetComponent<Barracks>();
                if(tower)ShowTowerStats(tower.GetProfile(_dragged?_dragged:hero?hero:tower.AssignedHero),tower.CurrentLevel,(_dragged?_dragged:hero)?(_dragged?_dragged:hero).Level:0,slot.BuildAnchor);
                else if(altar){_preview.ShowRange(slot.BuildAnchor,altar.PlacementRange);ShowDetails("AUTEL D’INVOCATION\nNiveau "+altar.CurrentLevel+"\nTroupes : "+altar.AliveSoldierCount+" / "+altar.MaximumSoldierCount+"\nZone de placement : "+altar.PlacementRange.ToString("0.#")+" m");}
            }
            else if(hero)
            {
                var compatible=_construction.Catalog.Where(d=>d&&d.prefab).Select(d=>d.prefab.GetComponent<TowerHeroStation>()).Where(t=>t).Select(t=>t.GetCompatibleProfile(hero)).FirstOrDefault(p=>p);
                if(compatible)
                {
                    ShowDetails(hero.HeroName+" · "+hero.ClasseName+"\n"+hero.ExperienceLabel+"\nPortée : "+compatible.GetRange(hero.Level).ToString("0.#")+" m\nPhysique : "+compatible.GetStat(1,Stat.PhysicDamage,hero.Level).ToString("0.#")+" · Magie : "+compatible.GetStat(1,Stat.MagicDamage,hero.Level).ToString("0.#")+"\nValeurs pour une tour de niveau 1");
                    if(hero.AssignedTower)ShowTowerStats(hero.AssignedTower.GetProfile(hero),hero.AssignedTower.CurrentLevel,hero.Level,hero.AssignedTower.transform);
                    return;
                }
                ShowDetails(hero.HeroName+" · "+hero.ClasseName+"\nNiveau "+hero.Level+" · "+hero.ExperienceLabel+"\n"+heros.ClassDescription(hero.Classe));
                if(hero.AssignedTower)_preview.ShowRange(hero.AssignedTower.transform,hero.AssignedTower.GetPreviewRange(hero));
            }
        }
        public void StopHover(){if(_dragged)return;_preview.Clear();if(_tooltip)_tooltip.gameObject.SetActive(false);}
        private void ShowDetails(string text)
        {
            bool right=_selected==null||_radial.anchoredPosition.x<0;
            Anchor(_tooltip,new Vector2(right?1:0,0),new Vector2(right?1:0,0),new Vector2(right?-24:364,24),new Vector2(350,224));
            _tooltip.gameObject.SetActive(true);_details.text=text;
        }
        private void ShowTowerStats(SOTower profile,int level,int heroLevel,Transform anchor)
        {
            if(!profile)return;_preview.Clear();_preview.ShowRange(anchor,profile.GetRange(heroLevel));
            ShowDetails(profile.TowerName+" · niveau "+level+"\nPortée : "+profile.GetRange(heroLevel).ToString("0.#")+" m\nPhysique : "+profile.GetStat(level,Stat.PhysicDamage,heroLevel).ToString("0.#")+"  ·  Magie : "+profile.GetStat(level,Stat.MagicDamage,heroLevel).ToString("0.#")+"\nAttaques/s : "+profile.GetStat(level,Stat.AttackSpeed,heroLevel).ToString("0.##")+"\n"+profile.EffectDescription);
        }

        public void Open(DefenseBuildSlot slot)
        {
            Close();_construction.Close();BarracksFlagPlacement.CancelActivePlacement();_selected=slot;_demolitionPending=false;BuildRadial();_radial.gameObject.SetActive(true);PlaceRadial();
        }
        private void PlaceRadial()
        {
            var screen=_view.MapCamera.WorldToScreenPoint(_selected.BuildAnchor.position);RectTransformUtility.ScreenPointToLocalPointInRectangle(_root,screen,null,out var p);
            var size=_root.rect.size;p.x=Mathf.Clamp(p.x,-size.x*.5f+650,size.x*.5f-310);p.y=Mathf.Clamp(p.y,-size.y*.5f+250,size.y*.5f-240);_radial.anchoredPosition=p;
        }
        private void BuildRadial()
        {
            foreach(Transform child in _radial){child.gameObject.SetActive(false);Destroy(child.gameObject);}_refreshActions.Clear();
            var ring=new GameObject("ActionCircle",typeof(RectTransform),typeof(DefenseMapRing)).GetComponent<DefenseMapRing>();ring.transform.SetParent(_radial,false);Anchor(ring.rectTransform,new Vector2(.5f,.5f),new Vector2(.5f,.5f),Vector2.zero,new Vector2(420,340));ring.color=new Color(Accent.r,Accent.g,Accent.b,.65f);ring.raycastTarget=false;
            var center=NewImage("Context",_radial,Card,14);Anchor(center.rectTransform,new Vector2(.5f,.5f),new Vector2(.5f,.5f),Vector2.zero,new Vector2(200,62));
            var title=NewText("Title",center.transform,_selected.IsOccupied?"DÉFENSE · NIVEAU "+_selected.Occupant.GetComponent<Building>().CurrentLevel:"CONSTRUIRE",20,Accent,TextAlignmentOptions.Center,FontStyles.Bold);Stretch(title.rectTransform);title.raycastTarget=false;
            if(!_selected.IsOccupied)
            {
                int index=0;foreach(var def in _construction.Catalog.Where(d=>d&&d.prefab).OrderBy(d=>d.prefab.GetComponent<Barracks>()?2:d.name.IndexOf("Chaman",StringComparison.OrdinalIgnoreCase)>=0?0:1))
                {
                    var definition=def;float angle=(150-index*120)*Mathf.Deg2Rad;index++;
                    var button=Action(def.displayName,new Vector2(Mathf.Cos(angle)*210,Mathf.Sin(angle)*170),()=>{if(!_construction.TryBuild(_selected,definition,out var reason))_message.text=reason;else Close();},()=>PreviewBuild(definition));
                    var symbol=def.prefab.GetComponent<Barracks>()?"Tank":def.name.IndexOf("Chaman",StringComparison.OrdinalIgnoreCase)>=0?"ChamanFeu":"ArcLong";
                    var icon=new GameObject("DefenseIcon",typeof(RectTransform),typeof(RawImage)).GetComponent<RawImage>();icon.transform.SetParent(button.transform,false);icon.texture=Resources.Load<Texture2D>("HeroClasses/"+symbol);icon.raycastTarget=false;Anchor(icon.rectTransform,new Vector2(0,.5f),new Vector2(0,.5f),new Vector2(12,21),new Vector2(35,35));button.Label.rectTransform.offsetMin=new Vector2(53,40);
                    Costs(button.transform,def.costs);_refreshActions.Add(()=>{bool ok=_construction.CanBuild(_selected,definition,out _);button.GetComponent<Button>().interactable=ok;return ok;});
                }
            }
            else
            {
                var building=_selected.Occupant.GetComponent<Building>();
                var upgrade=Action(building.IsMaxLevel?"Niveau maximum":"Améliorer",new Vector2(-210,110),()=>{if(!_construction.CanBuildNow)return;if(_village.TryUpgrade(building)){BuildRadial();}else{_village.CanUpgrade(building,out var reason);_message.text=reason;}},()=>PreviewUpgrade(building));
                Costs(upgrade.transform,building.GetNextLevelData()?.upgradeCost);_refreshActions.Add(()=>{bool ok=_construction.CanBuildNow&&_village.CanUpgrade(building,out _);upgrade.GetComponent<Button>().interactable=ok;return ok;});
                var demolish=Action(_demolitionPending?"Confirmer ?":"Démolir",new Vector2(210,110),()=>{if(!_demolitionPending){_demolitionPending=true;BuildRadial();return;}if(_construction.TryDemolish(building,out var reason))Close();else _message.text=reason;},()=>ShowDetails("DÉMOLITION\nRemboursement de 50 % des ressources investies\n"+_construction.RefundLabel(building)));
                Costs(demolish.transform,_construction.RefundPreview(building).Select(p=>new ResourceCost{item=p.Key,amount=p.Value}));
                _refreshActions.Add(()=>{bool ok=_construction.CanDemolish(building);demolish.GetComponent<Button>().interactable=ok;return ok;});
                var placement=building.GetComponent<BarracksFlagPlacement>();if(placement)
                {
                    var move=Action("Déplacer les troupes",new Vector2(0,-170),()=>{if(!_construction.CanBuildNow)return;Close();placement.BeginPlacement(null,_view);},()=>Hover(null,_selected));
                    _refreshActions.Add(()=>{move.GetComponent<Button>().interactable=_construction.CanBuildNow;return _construction.CanBuildNow;});
                }
            }
            var cancel=NewButton(_radial,"×",Close,ButtonStyle.Danger,25);Anchor((RectTransform)cancel.transform,new Vector2(.5f,.5f),new Vector2(.5f,.5f),new Vector2(245,-155),new Vector2(48,48));
        }
        private Core.PauseMenu.PauseButton Action(string label,Vector2 position,Action action,Action hover)
        {
            var button=NewButton(_radial,label,action,ButtonStyle.Secondary,20);Anchor((RectTransform)button.transform,new Vector2(.5f,.5f),new Vector2(.5f,.5f),position,new Vector2(192,116));
            button.Label.alignment=TextAlignmentOptions.Center;button.Label.textWrappingMode=TextWrappingModes.Normal;button.Label.rectTransform.offsetMin=new Vector2(12,40);button.Label.rectTransform.offsetMax=new Vector2(-12,-8);
            var pointer=button.gameObject.AddComponent<DefenseMapPointer>();pointer.owner=this;pointer.onHover=hover;return button;
        }
        private void Costs(Transform parent,IEnumerable<ResourceCost> costs)
        {
            var entries=costs?.Where(c=>c.item&&c.amount>0).ToArray()??Array.Empty<ResourceCost>();
            if(entries.Length==0){var text=NewText("Cost",parent,"—",16,TextMuted,TextAlignmentOptions.Center);Anchor(text.rectTransform,new Vector2(.5f,0),new Vector2(.5f,0),new Vector2(0,10),new Vector2(170,28));return;}
            var row=NewRect("Costs",parent);Anchor(row,new Vector2(.5f,0),new Vector2(.5f,0),new Vector2(0,7),new Vector2(180,32));HStack(row.gameObject,6);
            foreach(var cost in entries){var cell=NewRect("Resource_"+cost.item.DisplayName,row);Layout(cell.gameObject,flexW:1);var image=NewImage("Icon",cell,Color.white,0);image.sprite=cost.item.Icon;image.preserveAspect=true;image.raycastTarget=false;Anchor(image.rectTransform,new Vector2(0,.5f),new Vector2(0,.5f),Vector2.zero,new Vector2(24,24));var text=NewText("Amount",cell,cost.amount.ToString(),16,TextMain);Stretch(text.rectTransform);text.rectTransform.offsetMin=new Vector2(27,0);text.raycastTarget=false;}
        }
        private void PreviewUpgrade(Building building)
        {
            var station=building.GetComponent<TowerHeroStation>();
            if(station && !building.IsMaxLevel) ShowTowerStats(station.GetProfile(station.AssignedHero),building.CurrentLevel+1,station.AssignedHero?station.AssignedHero.Level:0,_selected.BuildAnchor);
            else Hover(null,_selected);
        }
        private void PreviewBuild(DefenseBuildingDefinition def)
        {
            if(_selected==null)return;_preview.Clear();_preview.Show(_selected.BuildAnchor,def);var tower=def.prefab.GetComponent<Tower>();
            if(tower){var profile=tower.BaseProfile;ShowDetails(def.displayName+"\nPortée : "+profile.GetRange(0).ToString("0.#")+" m\nPhysique : "+profile.GetStat(1,Stat.PhysicDamage,0).ToString("0.#")+" · Magie : "+profile.GetStat(1,Stat.MagicDamage,0).ToString("0.#")+"\nAttaques/s : "+profile.GetStat(1,Stat.AttackSpeed,0).ToString("0.##"));}
            else ShowDetails(def.displayName+"\nInvoque des troupes selon le héros affecté.\nHDV niveau "+def.requiredTownHallLevel+" requis.");
            if(!_construction.CanBuild(_selected,def,out var reason))_details.text+="\n<color=#F19B83>"+reason+"</color>";
        }
        public void Close(){_selected=null;_refreshActions.Clear();_preview.Clear();if(_radial)_radial.gameObject.SetActive(false);if(_tooltip)_tooltip.gameObject.SetActive(false);}
        private void OnDestroy(){if(_view){_view.OnMapAreaChanged-=Close;_view.OnExitedVillageView-=Close;_view.OnMapSelectionChanging-=Close;}_preview.Dispose();if(_root)Destroy(_root.gameObject);}
    }

    public sealed class DefenseMapRing : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();var size=rectTransform.rect.size*.5f;
            for(int i=0;i<80;i++)
            {
                float a=i*Mathf.PI/40,b=(i+1)*Mathf.PI/40;var da=new Vector2(Mathf.Cos(a),Mathf.Sin(a));var db=new Vector2(Mathf.Cos(b),Mathf.Sin(b));int start=mesh.currentVertCount;
                mesh.AddVert(Vector2.Scale(da,size),color,Vector2.zero);mesh.AddVert(Vector2.Scale(db,size),color,Vector2.zero);mesh.AddVert(Vector2.Scale(db,size-Vector2.one*2.5f),color,Vector2.zero);mesh.AddVert(Vector2.Scale(da,size-Vector2.one*2.5f),color,Vector2.zero);mesh.AddTriangle(start,start+1,start+2);mesh.AddTriangle(start,start+2,start+3);
            }
        }
    }

    public sealed class DefenseMapPointer : MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,IBeginDragHandler,IDragHandler,IEndDragHandler,IPointerClickHandler,ISelectHandler
    {
        public DefenseMapUI owner;public heros hero;public DefenseBuildSlot slot;public Action onHover;
        public void OnPointerEnter(PointerEventData e){if(onHover!=null)onHover();else owner.Hover(hero,slot);}
        public void OnPointerExit(PointerEventData e)=>owner.StopHover();
        public void OnSelect(BaseEventData e){if(onHover!=null)onHover();}
        public void OnBeginDrag(PointerEventData e){owner.BeginDrag(hero);owner.Drag(e.position);}
        public void OnDrag(PointerEventData e)=>owner.Drag(e.position);
        public void OnEndDrag(PointerEventData e)=>owner.EndDrag(e.position);
        public void OnPointerClick(PointerEventData e){if(slot&&owner.DraggedHero==null)owner.Open(slot);}
    }
}


using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenCity.EditorTools.TwoWheel;
using UnityEditor;
using UnityEngine;

namespace OpenCity.Tests
{
    [TestFixture("tallow_city")]
    [TestFixture("basalt_roadster")]
    public sealed class TwoWheelAssetsTests
    {
        private const float PositionTolerance = .002f;
        private const float AngleTolerance = .5f;
        private readonly string id;
        private GameObject instance;
        private Dictionary<string, Transform> nodes;
        private TwoWheelModelSpec spec;

        public TwoWheelAssetsTests(string id) => this.id = id;

        [SetUp]
        public void LoadModel()
        {
            spec = TwoWheelModelSpec.Load(id);
            var prefab = Resources.Load<GameObject>($"{TwoWheelAssetBuilder.ModelResources}/{id}");
            Assert.That(prefab, Is.Not.Null, id);
            instance = Object.Instantiate(prefab);
        }

        [TearDown]
        public void DestroyModel()
        {
            if (instance != null)
                Object.DestroyImmediate(instance);
            nodes = null;
        }

        [Test]
        public void ModelContainsEachRequiredNodeAndNoSimulationComponents()
        {
            var transforms = instance.GetComponentsInChildren<Transform>(true);
            foreach (string name in spec.nodes.required)
                Assert.That(transforms.Count(transform => transform.name == name), Is.EqualTo(1), name);
            Assert.That(instance.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            Assert.That(instance.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(instance.GetComponentsInChildren<MonoBehaviour>(true), Is.Empty);
            Assert.That(instance.GetComponentsInChildren<Animator>(true), Is.Empty);
        }

        [Test]
        public void MovingNodesHaveTheSpecifiedHierarchy()
        {
            IsChild("Steer_F", "Body");
            IsChild("Fork_Lower", "Steer_F");
            IsChild("Handlebar", "Steer_F");
            IsChild("Wheel_F", "Fork_Lower");
            IsChild("Tire_F", "Wheel_F");
            IsChild("Wheel_R", "Steer_R");
            IsChild("Tire_R", "Wheel_R");
            IsChild("HP_FrontAxle", "Wheel_F");
            IsChild("HP_RearAxle", "Wheel_R");
            IsChild("HP_Grip_L", "Handlebar");
            IsChild("HP_Grip_R", "Handlebar");
            IsChild("HP_Seat", "Body");
            IsChild("HP_FootDown_L", "Body");
            IsChild("HP_LampHead", "Steer_F");
            IsChild("HP_LampTail", "Body");
            IsChild("Kickstand", "Body");

            if (id == "basalt_roadster")
            {
                IsChild("Swingarm", "Body");
                IsChild("Steer_R", "Swingarm");
                IsChild("HP_Foot_L", "Body");
                IsChild("HP_Foot_R", "Body");
                IsChild("HP_Indicator_FL", "Steer_F");
                IsChild("HP_Indicator_FR", "Steer_F");
                IsChild("HP_Indicator_RL", "Body");
                IsChild("HP_Indicator_RR", "Body");
                return;
            }

            IsChild("Steer_R", "Body");
            IsChild("Crank", "Body");
            IsChild("Pedal_L", "Crank");
            IsChild("Pedal_R", "Crank");
            IsChild("HP_Foot_L", "Pedal_L");
            IsChild("HP_Foot_R", "Pedal_R");
        }

        [Test]
        public void AllHardPointsMatchInModelSpace()
        {
            var hardPoints = spec.hardPoints;
            var expected = new Dictionary<string, float[]>
            {
                ["HP_Seat"] = hardPoints.seat,
                ["HP_Grip_L"] = hardPoints.gripL,
                ["HP_Grip_R"] = hardPoints.gripR,
                ["HP_FootDown_L"] = hardPoints.footDownL,
                ["HP_LampHead"] = hardPoints.lampHead,
                ["HP_LampTail"] = hardPoints.lampTail,
                ["Kickstand"] = hardPoints.kickstandPivot,
                ["HP_FrontAxle"] = spec.geometry.frontAxle,
                ["HP_RearAxle"] = spec.geometry.rearAxle
            };
            if (hardPoints.pegs != null)
            {
                expected["HP_Foot_L"] = hardPoints.pegs.footL;
                expected["HP_Foot_R"] = hardPoints.pegs.footR;
                expected["HP_Indicator_FL"] = hardPoints.indicatorFL;
                expected["HP_Indicator_FR"] = hardPoints.indicatorFR;
                expected["HP_Indicator_RL"] = hardPoints.indicatorRL;
                expected["HP_Indicator_RR"] = hardPoints.indicatorRR;
            }

            float max = 0;
            foreach (var (name, point) in expected)
            {
                float error = Vector3.Distance(ModelPosition(Node(name)), TwoWheelModelSpec.Point(point));
                max = Mathf.Max(max, error);
                Assert.That(error, Is.LessThanOrEqualTo(PositionTolerance),
                    $"{name}: observed {ModelPosition(Node(name)):F5}, expected {TwoWheelModelSpec.Point(point):F5}");
            }
            TestContext.WriteLine($"{id}: maximum static hard-point error {max * 1000:F6} mm");

            if (id == "tallow_city")
                CheckBicyclePedalPositions();
        }

        [Test]
        public void AxlesTyresAndSteeringAxisMatchGeometry()
        {
            var g = spec.geometry;
            AssertPosition("Wheel_F", g.frontAxle);
            AssertPosition("Wheel_R", g.rearAxle);
            AssertPosition("Steer_F", g.headTubeTop);
            AssertPosition("Fork_Lower", g.headTubeBottom);
            Assert.That(ModelPosition(Node("Wheel_F")).z - ModelPosition(Node("Wheel_R")).z,
                Is.EqualTo(g.wheelbaseM).Within(PositionTolerance));
            AssertAxis("Wheel_F", Vector3.right, Node("Wheel_F").right);
            AssertAxis("Wheel_R", Vector3.right, Node("Wheel_R").right);
            var steeringUp = TwoWheelModelSpec.Point(g.steeringAxisDir).normalized;
            AssertAxis("Steer_F", steeringUp, Node("Steer_F").up);
            AssertAxis("Fork_Lower", steeringUp, Node("Fork_Lower").up);

            var steerPosition = ModelPosition(Node("Steer_F"));
            var steerAxis = instance.transform.InverseTransformDirection(Node("Steer_F").up);
            float axisGround = steerPosition.z - steerPosition.y * steerAxis.z / steerAxis.y;
            Assert.That(axisGround, Is.EqualTo(g.steeringAxisGroundZ).Within(PositionTolerance));
            Assert.That(axisGround - ModelPosition(Node("Wheel_F")).z, Is.EqualTo(g.trailM).Within(PositionTolerance));

            for (int lod = 0; lod < 3; ++lod)
            {
                AssertRadius("F", lod, g.wheelRadiusFM);
                AssertRadius("R", lod, g.wheelRadiusRM);
            }
            if (id == "basalt_roadster")
            {
                AssertPosition("Swingarm", g.swingarmPivot);
                AssertAxis("Swingarm", Vector3.right, Node("Swingarm").right);
            }
            else
            {
                AssertPosition("Crank", g.bottomBracket);
                AssertAxis("Crank", Vector3.right, Node("Crank").right);
            }
        }

        [Test]
        public void SteeringAndForkMoveTheWheelOnTheSteeringAxis()
        {
            var steer = Node("Steer_F");
            var fork = Node("Fork_Lower");
            var wheel = Node("Wheel_F");
            Vector3 axis = TwoWheelModelSpec.Point(spec.geometry.steeringAxisDir).normalized;
            Vector3 center = ModelPosition(steer);
            Vector3 start = ModelPosition(wheel);
            Vector3 rear = ModelPosition(Node("Wheel_R"));
            const float angle = 32f;

            steer.Rotate(Vector3.up, angle, Space.Self);
            var expected = center + Quaternion.AngleAxis(angle, axis) * (start - center);
            Assert.That(Vector3.Distance(ModelPosition(wheel), expected), Is.LessThan(PositionTolerance));
            Assert.That(Vector3.Distance(ModelPosition(Node("Wheel_R")), rear), Is.LessThan(PositionTolerance));
            Assert.That(Vector3.Distance(ModelPosition(wheel), start), Is.GreaterThan(.010f));

            fork.Translate(Vector3.down * .035f, Space.Self);
            Assert.That(Vector3.Distance(ModelPosition(wheel), expected - axis * .035f),
                Is.LessThan(PositionTolerance));
        }

        [Test]
        public void PivotsCarryTheRearAxleOrPedals()
        {
            const float angle = 27f;
            if (id == "basalt_roadster")
            {
                var swingarm = Node("Swingarm");
                var center = ModelPosition(swingarm);
                var rear = Node("HP_RearAxle");
                var initial = ModelPosition(rear);
                var front = ModelPosition(Node("HP_FrontAxle"));
                swingarm.Rotate(Vector3.right, angle, Space.Self);
                var expected = center + Quaternion.AngleAxis(angle, Vector3.right) * (initial - center);
                Assert.That(Vector3.Distance(ModelPosition(rear), expected), Is.LessThan(PositionTolerance));
                Assert.That(Vector3.Distance(ModelPosition(Node("HP_FrontAxle")), front), Is.LessThan(PositionTolerance));
                return;
            }

            var crank = Node("Crank");
            var bracket = ModelPosition(crank);
            var pedalL = Node("Pedal_L");
            var pedalR = Node("Pedal_R");
            var initialL = ModelPosition(pedalL);
            var initialR = ModelPosition(pedalR);
            crank.Rotate(Vector3.right, angle, Space.Self);
            var rotation = Quaternion.AngleAxis(angle, Vector3.right);
            foreach (var (label, pedal, initial) in new[] { ("L", pedalL, initialL), ("R", pedalR, initialR) })
            {
                pedal.Rotate(Vector3.right, -angle, Space.Self);
                var expected = bracket + rotation * (initial - bracket);
                Assert.That(Vector3.Distance(ModelPosition(Node("HP_Foot_" + label)), expected),
                    Is.LessThan(PositionTolerance));
                AssertAxis(pedal.name, Vector3.up, pedal.up);
            }
        }

        [Test]
        public void AllRenderersBelongToOneThreeLevelGroupWithinBudget()
        {
            var groups = instance.GetComponentsInChildren<LODGroup>(true);
            Assert.That(groups.Length, Is.EqualTo(1));
            Assert.That(groups[0].transform, Is.SameAs(instance.transform));
            var levels = groups[0].GetLODs();
            Assert.That(levels.Length, Is.EqualTo(3));
            var budgets = spec.lodTriangles;
            var limits = new[] { budgets.lod0, budgets.lod1, budgets.lod2 };
            var counts = new int[3];
            for (int lod = 0; lod < levels.Length; ++lod)
            {
                var renderers = levels[lod].renderers;
                Assert.That(renderers, Is.Not.Empty);
                foreach (var renderer in renderers)
                {
                    Assert.That(renderer.name, Is.EqualTo($"{renderer.transform.parent.name}_LOD{lod}"));
                    var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                    counts[lod] += TwoWheelAssetBuilder.CountTriangles(mesh);
                }
                Assert.That(counts[lod], Is.InRange(1, limits[lod]), $"LOD {lod}");
                if (lod > 0)
                    Assert.That(counts[lod], Is.LessThan(counts[lod - 1]));
            }
            CollectionAssert.AreEquivalent(instance.GetComponentsInChildren<Renderer>(true),
                levels.SelectMany(level => level.renderers).ToArray());
            TestContext.WriteLine($"{id}: LOD0/1/2 {string.Join(", ", counts)} triangles");
        }

        [Test]
        public void EveryMaterialIsMappedToItsUrpLitSlot()
        {
            var seen = new HashSet<string>();
            foreach (var renderer in instance.GetComponentsInChildren<MeshRenderer>(true))
            {
                var materials = renderer.sharedMaterials;
                Assert.That(materials.Length,
                    Is.EqualTo(renderer.GetComponent<MeshFilter>().sharedMesh.subMeshCount), renderer.name);
                foreach (var material in materials)
                {
                    Assert.That(material, Is.Not.Null, renderer.name);
                    Assert.That(material.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"), material.name);
                    Assert.That(spec.materials, Does.Contain(material.name), renderer.name);
                    Assert.That(AssetDatabase.GetAssetPath(material),
                        Is.EqualTo($"{TwoWheelAssetBuilder.Folder}/Materials/{id}/{material.name}.mat"));
                    if (material.name.StartsWith("Lamp_"))
                    {
                        Assert.That(material.IsKeywordEnabled("_EMISSION"), Is.True, material.name);
                        Assert.That(material.GetColor("_EmissionColor"), Is.EqualTo(Color.black), material.name);
                    }
                    seen.Add(material.name);
                }
            }
            CollectionAssert.AreEquivalent(spec.materials, seen);
            if (id == "basalt_roadster")
            {
                foreach (string end in new[] { "FL", "FR", "RL", "RR" })
                {
                    var anchor = Node("HP_Indicator_" + end);
                    var lenses = anchor.GetComponentsInChildren<MeshRenderer>(true);
                    Assert.That(lenses.Length, Is.EqualTo(3), anchor.name);
                    foreach (var lens in lenses)
                    {
                        Assert.That(lens.sharedMaterials.Length, Is.EqualTo(1), lens.name);
                        Assert.That(lens.sharedMaterial.name, Is.EqualTo("Lamp_Indicator"), lens.name);
                    }
                }
            }
        }

        private Transform Node(string name)
        {
            nodes ??= instance.GetComponentsInChildren<Transform>(true).ToDictionary(node => node.name);
            Assert.That(nodes.ContainsKey(name), Is.True, name);
            return nodes[name];
        }

        private void IsChild(string child, string parent) => Assert.That(Node(child).parent, Is.SameAs(Node(parent)), child);

        private Vector3 ModelPosition(Transform transform) => instance.transform.InverseTransformPoint(transform.position);

        private void AssertPosition(string name, float[] expected)
        {
            var point = TwoWheelModelSpec.Point(expected);
            Assert.That(Vector3.Distance(ModelPosition(Node(name)), point), Is.LessThanOrEqualTo(PositionTolerance),
                $"{name}: observed {ModelPosition(Node(name)):F5}, expected {point:F5}");
        }

        private void AssertAxis(string name, Vector3 expected, Vector3 world)
        {
            var observed = instance.transform.InverseTransformDirection(world);
            Assert.That(Vector3.Angle(expected, observed), Is.LessThanOrEqualTo(AngleTolerance),
                $"{name}: observed {observed:F5}, expected {expected:F5}");
        }

        private void AssertRadius(string end, int lod, float expected)
        {
            var tyre = Node($"Tire_{end}_LOD{lod}").GetComponent<Renderer>();
            var halfExtents = tyre.bounds.extents;
            Assert.That(halfExtents.y, Is.EqualTo(expected).Within(PositionTolerance), $"{tyre.name} vertical radius");
            Assert.That(halfExtents.z, Is.EqualTo(expected).Within(PositionTolerance), $"{tyre.name} longitudinal radius");
            Assert.That(Vector3.Distance(tyre.bounds.center, Node($"Wheel_{end}").position),
                Is.LessThanOrEqualTo(PositionTolerance), $"{tyre.name} bounds centre");
        }

        private void CheckBicyclePedalPositions()
        {
            var g = spec.geometry;
            var center = TwoWheelModelSpec.Point(g.bottomBracket);
            var left = ModelPosition(Node("HP_Foot_L"));
            var right = ModelPosition(Node("HP_Foot_R"));
            Assert.That(left.x, Is.EqualTo(-g.pedalSpindleX).Within(PositionTolerance));
            Assert.That(right.x, Is.EqualTo(g.pedalSpindleX).Within(PositionTolerance));
            Assert.That(Vector3.Distance((left + right) * .5f, center), Is.LessThan(PositionTolerance));
            foreach (var (label, point) in new[] { ("L", left), ("R", right) })
            {
                Assert.That(Vector2.Distance(new Vector2(point.y, point.z), new Vector2(center.y, center.z)),
                    Is.EqualTo(g.crankLengthM).Within(PositionTolerance));
                Assert.That(Vector3.Distance(point, ModelPosition(Node("Pedal_" + label))), Is.LessThan(PositionTolerance));
            }
        }
    }
}

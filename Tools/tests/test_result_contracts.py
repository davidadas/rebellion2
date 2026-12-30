"""Exercise generation in a scratch source tree without modifying a Unity project."""

import pathlib
import subprocess
import tempfile
import unittest
import xml.etree.ElementTree as ET

TOOL = pathlib.Path(__file__).resolve().parents[1] / "ResultContracts"
PROJECT = TOOL / "ResultContracts.csproj"


class ResultContractsTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet", "build", str(PROJECT), "-v", "quiet"], check=True)

    def test_new_result_generates_all_outputs_and_rejects_drift(self):
        with tempfile.TemporaryDirectory() as work:
            root = pathlib.Path(work)
            game = root / "Assets/Scripts/Game"
            scripting = root / "Assets/Scripts/Gameplay/Scripting"
            (game / "Scripting").mkdir(parents=True)
            scripting.mkdir(parents=True)
            (scripting / "GameTriggerMatcher.cs").write_text("")
            source = game / "NewResult.cs"
            source.write_text("""
                [ScriptResult("NewEvent")]
                public class DeliveryResult : GameResult
                {
                    [ScriptField("Count", "Quantity")]
                    public int Amount { get; set; }
                    public int Unpublished { get; set; }
                }
            """)
            schema = root / "events.xsd"
            schema.write_text("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
  <xs:simpleType name="NonBlankStringType"><xs:restriction base="xs:string"/></xs:simpleType>
  <xs:complexType name="TriggerArgumentBindingsType"/>
  <!-- ResultContracts: arguments -->
  <!-- ResultContracts: end arguments -->
  <!-- ResultContracts: subscriptions -->
  <!-- ResultContracts: end subscriptions -->
</xs:schema>""")

            def generate(*options):
                return subprocess.run(
                    ["dotnet", str(TOOL / "bin/Debug/net8.0/ResultContracts.dll"),
                     str(schema), *options],
                    cwd=root, capture_output=True, text=True,
                )

            initial = generate()
            self.assertEqual(initial.returncode, 0, initial.stderr)
            self.assertEqual(generate("--check").returncode, 0)
            definitions = (game / "Scripting/ResultContracts.g.cs").read_text()
            runtime = (scripting / "ResultMatchers.g.cs").read_text()
            self.assertIn("typeof(DeliveryResult)", definitions)
            self.assertIn("int? Quantity", definitions)
            self.assertIn("r.Amount", runtime)
            self.assertNotIn("Unpublished", definitions + runtime + schema.read_text())
            xml = ET.parse(schema)
            self.assertIsNotNone(xml.find(".//*[@name='NewEvent']"))
            self.assertIsNotNone(xml.find(".//*[@value='Count']"))
            self.assertEqual(xml.find(".//*[@name='Quantity']").get("type"), "xs:int")

            # Changing an internal name changes the accessor but preserves authored XML.
            original = schema.read_bytes()
            source.write_text(source.read_text().replace("Amount", "Units"))
            self.assertIn("Stale", generate("--check").stderr)
            self.assertEqual(generate().returncode, 0)
            self.assertEqual(schema.read_bytes(), original)
            self.assertIn("r.Units", (scripting / "ResultMatchers.g.cs").read_text())

            source.write_text(source.read_text() + '\n[ScriptResult("NewEvent")] class Other : GameResult {}')
            self.assertIn("Duplicate event", generate().stderr)
            self.assertEqual(schema.read_bytes(), original)

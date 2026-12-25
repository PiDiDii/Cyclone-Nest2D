import tempfile
import unittest
import zipfile
from pathlib import Path

from tools.audit_ncex_technology import audit


class TechnologyAuditTests(unittest.TestCase):
    def fixture(self, folder, layer_params, global_params):
        path = Path(folder) / "test.ncex"
        with zipfile.ZipFile(path, "w") as archive:
            archive.writestr("CAD/Technology.xml",
                             f'<Technology><Layer params="{layer_params}"/></Technology>')
            archive.writestr("CNC/Plate0.xml",
                             '<root><cnc><item href="CNC/Plate0.zua"/></cnc></root>')
            archive.writestr("CNC/Plate0.zua", "Path{LayerIndex=0;}")
            archive.writestr("CNC/GlobalParam.zua", global_params)
        return path

    def test_empty_process_data_is_reported(self):
        with tempfile.TemporaryDirectory() as folder:
            result = audit(self.fixture(folder, "[0] = {}", "GP = {}"))
        self.assertEqual("MISSING_PROCESS_MARKERS", result["status"])
        self.assertEqual([0], result["cad_layers_missing_punch"])
        self.assertFalse(result["global_punch_marker"])

    def test_markers_never_certify_machine_readiness(self):
        with tempfile.TemporaryDirectory() as folder:
            result = audit(self.fixture(folder, "[0] = {Punch = {}, Cut = {}}", "Punch = {}"))
        self.assertEqual("UNVERIFIED", result["status"])
        self.assertEqual([], result["cad_layers_missing_punch"])


if __name__ == "__main__":
    unittest.main()

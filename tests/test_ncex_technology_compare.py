import unittest
from decimal import Decimal

from tools.compare_ncex_technology import differences, parse_table, table_after


class TechnologyCompareTests(unittest.TestCase):
    def test_nested_tables_and_strings_are_data(self):
        a = table_after("GP = { [0] = { Punch = { Type = 2, [0] = { Name = [[a,b]] } }, Cut = {} } }", r"\bGP")
        self.assertEqual(Decimal(2), a["0"]["Punch"]["Type"])
        self.assertEqual([], differences(a, a))
        self.assertEqual(["Punch (only first)"], differences({"Punch": {}}, {}))

    def test_rejects_expressions_without_executing(self):
        with self.assertRaises(ValueError):
            parse_table("{ Punch = os.execute('anything') }", 0)


if __name__ == "__main__":
    unittest.main()

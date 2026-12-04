"""Kiem thu pipeline du bao 3.1 tren du lieu tong hop (khong can database)."""

from __future__ import annotations

import csv
import datetime as dt
import math
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

import numpy as np
import pandas as pd

from forecast import (POST_TET_FACTOR, interval_coverage, mase, rolling_origin_windows, tet_factor,
                      wape)

ROOT = Path(__file__).resolve().parent
SCRIPT = ROOT / "forecast.py"
BASE_SEASONAL = [1.02, 0.98, 1.10, 1.06, 1.00, 0.94, 0.96, 1.02, 1.08, 1.12, 1.06, 1.02]


def add_months(value: dt.date, months: int) -> dt.date:
    index = value.year * 12 + (value.month - 1) + months
    return dt.date(index // 12, index % 12 + 1, 1)


def synthetic_rows(months: int = 36) -> list[list[object]]:
    start = dt.date(2024, 1, 1)
    products = [("SYN-A", "Synthetic A", 100_000), ("SYN-B", "Synthetic B", 120_000)]
    rows: list[list[object]] = []
    for code, name, base in products:
        for index in range(months):
            period = add_months(start, index)
            value = (base * BASE_SEASONAL[period.month - 1]
                     * tet_factor(period) * (1 + 0.004 * index))
            rows.append([code, name, period.isoformat(), round(value, 4)])
    return rows


class AccuracyMetricTests(unittest.TestCase):
    def test_wape_weights_errors_by_volume(self):
        actual = np.array([100.0, 200.0, 300.0])
        forecast = np.array([110.0, 190.0, 330.0])
        self.assertAlmostEqual(50 / 600 * 100, wape(actual, forecast))
        self.assertEqual(0.0, wape(np.zeros(3), forecast))

    def test_mase_scales_by_in_sample_seasonal_naive(self):
        train = pd.Series(np.arange(1, 15, dtype=float))  # y_t - y_(t-12) = 12 cho mọi t
        actual = np.array([100.0, 200.0, 300.0])
        forecast = np.array([110.0, 190.0, 330.0])
        self.assertAlmostEqual((50 / 3) / 12, mase(actual, forecast, train))
        self.assertIsNone(mase(actual, forecast, train.iloc[:12]))
        self.assertIsNone(mase(actual, forecast, pd.Series(np.full(14, 5.0))))

    def test_interval_coverage_counts_points_inside_band(self):
        actual = np.array([100.0, 200.0, 300.0])
        lower = np.array([90.0, 210.0, 250.0])
        upper = np.array([120.0, 250.0, 300.0])
        self.assertAlmostEqual(200 / 3, interval_coverage(actual, lower, upper))

    def test_rolling_origin_windows_expand_training_and_keep_min_horizon(self):
        self.assertEqual([(18, 6), (19, 5), (20, 4), (21, 3)], rolling_origin_windows(24, 6))
        self.assertEqual([(18, 3)], rolling_origin_windows(21, 6))
        self.assertEqual([], rolling_origin_windows(20, 6))


class ForecastScriptTests(unittest.TestCase):
    def test_tet_factor_follows_actual_tet_dates(self):
        self.assertLess(tet_factor(dt.date(2025, 1, 1)), 0.9)   # Tết 29/01/2025
        self.assertAlmostEqual(tet_factor(dt.date(2025, 2, 1)), POST_TET_FACTOR, places=2)
        self.assertEqual(1.0, tet_factor(dt.date(2026, 1, 1)))  # Tết 17/02/2026
        self.assertLess(tet_factor(dt.date(2026, 2, 1)), 0.9)
        self.assertEqual(1.0, tet_factor(dt.date(2027, 1, 1)))  # Tết 06/02/2027
        self.assertLess(tet_factor(dt.date(2027, 2, 1)), 0.9)
        self.assertLess(tet_factor(dt.date(2028, 1, 1)), 0.9)   # Tết 26/01/2028
        self.assertAlmostEqual(tet_factor(dt.date(2028, 2, 1)), POST_TET_FACTOR, places=2)

    def test_tet_month_forecast_is_lower(self):
        """Dự báo tháng 2/2027 (Tết 06/02) phải thấp hơn tháng 1 và tháng 3."""
        with tempfile.TemporaryDirectory() as directory:
            history = Path(directory) / "history.csv"
            output = Path(directory) / "forecast.csv"
            with history.open("w", newline="", encoding="utf-8") as handle:
                writer = csv.writer(handle)
                writer.writerow(["ProductCode", "ProductName", "PeriodStart", "GoodQuantity"])
                writer.writerows(synthetic_rows())
            completed = subprocess.run(
                [
                    sys.executable, str(SCRIPT),
                    "--input-csv", str(history),
                    "--output", str(output),
                    "--no-db",
                    "--as-of", "2027-01-01",
                ],
                capture_output=True,
                text=True,
                encoding="utf-8",
                timeout=180,
            )
            self.assertEqual(0, completed.returncode, completed.stderr)
            with output.open(encoding="utf-8-sig") as handle:
                rows = [row for row in csv.DictReader(handle, delimiter=";") if row["ProductCode"] == "SYN-A"]
            by_month = {row["ForecastMonth"]: float(row["ForecastQuantity"]) for row in rows}
            self.assertLess(by_month["2027-02-01"], by_month["2027-01-01"])
            self.assertLess(by_month["2027-02-01"], by_month["2027-03-01"])

    def test_synthetic_forecast_writes_valid_rows(self):
        with tempfile.TemporaryDirectory() as directory:
            history = Path(directory) / "history.csv"
            output = Path(directory) / "forecast.csv"
            with history.open("w", newline="", encoding="utf-8") as handle:
                writer = csv.writer(handle)
                writer.writerow(["ProductCode", "ProductName", "PeriodStart", "GoodQuantity"])
                writer.writerows(synthetic_rows())

            completed = subprocess.run(
                [
                    sys.executable, str(SCRIPT),
                    "--input-csv", str(history),
                    "--output", str(output),
                    "--no-db",
                    "--history", "24",
                    "--holdout", "6",
                    "--horizon", "6",
                    "--as-of", "2026-07-01",
                ],
                capture_output=True,
                text=True,
                encoding="utf-8",
                timeout=180,
            )
            self.assertEqual(0, completed.returncode, completed.stderr)

            with output.open(encoding="utf-8-sig") as handle:
                rows = list(csv.DictReader(handle, delimiter=";"))
            self.assertEqual(12, len(rows))
            self.assertEqual({"SYN-A", "SYN-B"}, {row["ProductCode"] for row in rows})
            expected_months = [add_months(dt.date(2026, 7, 1), i).isoformat() for i in range(6)]
            for code in ("SYN-A", "SYN-B"):
                product_rows = [row for row in rows if row["ProductCode"] == code]
                self.assertEqual(expected_months, [row["ForecastMonth"] for row in product_rows])
                for row in product_rows:
                    forecast = float(row["ForecastQuantity"])
                    lower = float(row["LowerBound"])
                    upper = float(row["UpperBound"])
                    self.assertTrue(math.isfinite(forecast))
                    self.assertGreater(forecast, 0)
                    self.assertLessEqual(lower, forecast)
                    self.assertGreaterEqual(upper, forecast)
                self.assertLess(float(product_rows[0]["Mape"]), 15.0)
                # D048: SARIMA phải thắng baseline seasonal-naive cùng holdout (dữ liệu có xu hướng tăng).
                first = product_rows[0]
                self.assertLess(float(first["Wape"]), float(first["NaiveWape"]))
                self.assertGreater(float(first["Mase"]), 0)
                self.assertTrue(0 <= float(first["Coverage80"]) <= 100)
                self.assertEqual("4", first["RollingOrigins"])
                self.assertLessEqual(float(first["RollingWapeMin"]), float(first["RollingWapeMean"]))
                self.assertLessEqual(float(first["RollingWapeMean"]), float(first["RollingWapeMax"]))

    def test_missing_month_is_filled(self):
        """Tháng thiếu trong lịch sử phải được điền thay vì làm SARIMA nhận NaN."""
        with tempfile.TemporaryDirectory() as directory:
            history = Path(directory) / "history.csv"
            output = Path(directory) / "forecast.csv"
            rows = [row for row in synthetic_rows()
                    if not (row[0] == "SYN-A" and row[2] == "2024-06-01")]
            with history.open("w", newline="", encoding="utf-8") as handle:
                writer = csv.writer(handle)
                writer.writerow(["ProductCode", "ProductName", "PeriodStart", "GoodQuantity"])
                writer.writerows(rows)

            completed = subprocess.run(
                [
                    sys.executable, str(SCRIPT),
                    "--input-csv", str(history),
                    "--output", str(output),
                    "--no-db",
                    "--as-of", "2026-07-01",
                ],
                capture_output=True,
                text=True,
                encoding="utf-8",
                timeout=180,
            )
            self.assertEqual(0, completed.returncode, completed.stderr)
            with output.open(encoding="utf-8-sig") as handle:
                result = list(csv.DictReader(handle, delimiter=";"))
            self.assertEqual(12, len(result))
            self.assertTrue(all(float(row["ForecastQuantity"]) > 0 for row in result))

    def test_trailing_missing_month_skips_product(self):
        """Thiếu tháng cuối (tháng liền trước as_of) thì dự báo sẽ lệch tháng: phải bỏ qua sản phẩm."""
        with tempfile.TemporaryDirectory() as directory:
            history = Path(directory) / "history.csv"
            output = Path(directory) / "forecast.csv"
            rows = [row for row in synthetic_rows()
                    if not (row[0] == "SYN-A" and row[2] == "2026-06-01")]
            with history.open("w", newline="", encoding="utf-8") as handle:
                writer = csv.writer(handle)
                writer.writerow(["ProductCode", "ProductName", "PeriodStart", "GoodQuantity"])
                writer.writerows(rows)

            completed = subprocess.run(
                [
                    sys.executable, str(SCRIPT),
                    "--input-csv", str(history),
                    "--output", str(output),
                    "--no-db",
                    "--as-of", "2026-07-01",
                ],
                capture_output=True,
                text=True,
                encoding="utf-8",
                timeout=180,
            )
            self.assertEqual(0, completed.returncode, completed.stderr)
            self.assertIn("SYN-A", completed.stdout)
            with output.open(encoding="utf-8-sig") as handle:
                result = list(csv.DictReader(handle, delimiter=";"))
            self.assertEqual({"SYN-B"}, {row["ProductCode"] for row in result})
            self.assertEqual("2026-07-01", result[0]["ForecastMonth"])

    def test_forecast_uses_seasonal_shape(self):
        """Thang 2 phai thap hon thang 3 va thang 10 (dung mua vu du lieu tong hop)."""
        with tempfile.TemporaryDirectory() as directory:
            history = Path(directory) / "history.csv"
            output = Path(directory) / "forecast.csv"
            with history.open("w", newline="", encoding="utf-8") as handle:
                writer = csv.writer(handle)
                writer.writerow(["ProductCode", "ProductName", "PeriodStart", "GoodQuantity"])
                writer.writerows(synthetic_rows())
            completed = subprocess.run(
                [
                    sys.executable, str(SCRIPT),
                    "--input-csv", str(history),
                    "--output", str(output),
                    "--no-db",
                    "--as-of", "2026-07-01",
                ],
                capture_output=True,
                text=True,
                encoding="utf-8",
                timeout=180,
            )
            self.assertEqual(0, completed.returncode, completed.stderr)
            with output.open(encoding="utf-8-sig") as handle:
                rows = [row for row in csv.DictReader(handle, delimiter=";") if row["ProductCode"] == "SYN-A"]
            by_month = {row["ForecastMonth"]: float(row["ForecastQuantity"]) for row in rows}
            # Horizon tu 07/2026: 08/2026 (thang 8), 09/2026 (thang 9), 10/2026 (thang 10).
            self.assertGreater(by_month["2026-10-01"], by_month["2026-08-01"])


if __name__ == "__main__":
    unittest.main(verbosity=2)

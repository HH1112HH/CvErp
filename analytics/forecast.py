#!/usr/bin/env python
"""3.1 - Du bao san luong thang bang SARIMA va ghi ket qua vao SQL Server.

Mac dinh doc 24 thang lich su tu view vw_OutputMonthly, backtest holdout 6
thang de tinh MAE/MAPE/RMSE/WAPE/MASE, so voi baseline seasonal-naive cung
holdout, do ty le thuc te nam trong khoang 80%, rolling-origin backtest nhieu
cua so va Ljung-Box phan du (D048); fit lai toan bo chuoi va du bao 6 thang
tiep theo cho tung san pham. Ket qua ghi vao ForecastRuns/ForecastResults/
ForecastAccuracies; Power BI doc qua view vw_ForecastMonthly.

Vi du:
    python analytics/forecast.py --server ".\\SQLEXPRESS" --database CvErp
    python analytics/forecast.py --input-csv history.csv --output out.csv --no-db
"""

from __future__ import annotations

import argparse
import calendar
import csv
import datetime as dt
import math
import sys
import warnings
from dataclasses import dataclass
from pathlib import Path

import numpy as np
import pandas as pd
from statsmodels.stats.diagnostic import acorr_ljungbox
from statsmodels.tsa.statespace.sarimax import SARIMAX

warnings.filterwarnings("ignore")

MODEL_NAME = "SARIMA(0,1,1)(0,1,1,12)+Tết"
NAIVE_NAME = "SeasonalNaive+Tết"
DEFAULT_HISTORY_MONTHS = 24
MIN_SARIMA_MONTHS = 18
MIN_ROLLING_HORIZON = 3
SEASON = 12
SARIMA_BURN_IN = 1 + SEASON  # d + D·s quan sát đầu không có phần dư ý nghĩa
INTERVAL_ALPHA = 0.2  # khoảng tin cậy 80%
TET_LOST_WORKING_DAYS = 5
POST_TET_FACTOR = 0.97

# Ngày mùng 1 Tết Nguyên Đán (giờ Việt Nam) 2024–2040. Giữ đồng bộ với
# DbSeeder.History.cs; ngoài phạm vi dùng 10/02 làm mặc định.
TET_DATES = {
    2024: dt.date(2024, 2, 10),
    2025: dt.date(2025, 1, 29),
    2026: dt.date(2026, 2, 17),
    2027: dt.date(2027, 2, 6),
    2028: dt.date(2028, 1, 26),
    2029: dt.date(2029, 2, 13),
    2030: dt.date(2030, 2, 3),
    2031: dt.date(2031, 1, 23),
    2032: dt.date(2032, 2, 11),
    2033: dt.date(2033, 1, 31),
    2034: dt.date(2034, 2, 19),
    2035: dt.date(2035, 2, 8),
    2036: dt.date(2036, 1, 28),
    2037: dt.date(2037, 2, 15),
    2038: dt.date(2038, 2, 4),
    2039: dt.date(2039, 1, 24),
    2040: dt.date(2040, 2, 12),
}


@dataclass
class ProductSeries:
    item_id: int | None
    code: str
    name: str
    unit: str
    series: pd.Series


@dataclass
class Backcast:
    """Dự báo cho một cửa sổ kiểm định, đã áp lại hệ số Tết (thang gốc)."""
    model: str
    mean: np.ndarray
    lower: np.ndarray
    upper: np.ndarray


@dataclass
class RollingWindow:
    """Một origin của rolling-origin backtest: tổng sai số tuyệt đối và tổng thực tế."""
    train_months: int
    steps: int
    abs_error: float
    naive_abs_error: float
    actual_total: float


@dataclass
class Accuracy:
    """Độ chính xác backtest của một sản phẩm (D048)."""
    model: str
    holdout: int
    mae: float
    mape: float
    rmse: float
    wape: float
    mase: float | None
    naive_mape: float
    naive_wape: float
    naive_mase: float | None
    coverage: float
    abs_error: float
    naive_abs_error: float
    actual_total: float
    inside_count: int
    rolling: list[RollingWindow]

    @property
    def rolling_wapes(self) -> list[float]:
        return [window_wape(window.abs_error, window.actual_total) for window in self.rolling]


@dataclass
class ProductForecast:
    item_id: int | None
    code: str
    name: str
    unit: str
    accuracy: Accuracy
    months: list[dt.date]
    quantities: list[float]
    lowers: list[float]
    uppers: list[float]
    model: str
    ljung_box_p: float | None

    @property
    def mae(self) -> float:
        return self.accuracy.mae

    @property
    def mape(self) -> float:
        return self.accuracy.mape

    @property
    def rmse(self) -> float:
        return self.accuracy.rmse

    @property
    def holdout(self) -> int:
        return self.accuracy.holdout


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="SARIMA forecast for CvErp production output")
    parser.add_argument("--server", default=r".\SQLEXPRESS", help="SQL Server instance")
    parser.add_argument("--database", default="CvErp", help="Database name")
    parser.add_argument("--driver", default=None, help="ODBC driver name (auto-detect if omitted)")
    parser.add_argument("--input-csv", type=Path, default=None,
                        help="CSV dau vao thay cho database (ProductCode,ProductName,PeriodStart,GoodQuantity)")
    parser.add_argument("--output", type=Path, default=None, help="CSV ket qua (mac dinh artifacts/forecast.csv)")
    parser.add_argument("--horizon", type=int, default=6, help="So thang du bao")
    parser.add_argument("--holdout", type=int, default=6, help="So thang backtest")
    parser.add_argument("--history", type=int, default=DEFAULT_HISTORY_MONTHS, help="So thang lich su dung de fit")
    parser.add_argument("--as-of", type=str, default=None, help="Thang bat dau du bao YYYY-MM-DD (de test/reproduce)")
    parser.add_argument("--no-db", action="store_true", help="Khong ghi database, chi xuat CSV")
    return parser.parse_args()


def month_start(value: dt.date) -> dt.date:
    return dt.date(value.year, value.month, 1)


def add_months(value: dt.date, months: int) -> dt.date:
    index = value.year * 12 + (value.month - 1) + months
    return dt.date(index // 12, index % 12 + 1, 1)


def working_days(month: dt.date) -> int:
    days = calendar.monthrange(month.year, month.month)[1]
    return sum(1 for day in range(1, days + 1)
               if dt.date(month.year, month.month, day).weekday() < 5)


def tet_factor(month: dt.date) -> float:
    """Hệ số sản xuất của tháng theo ngày Tết thực tế (tháng 1 hoặc tháng 2)."""
    tet = TET_DATES.get(month.year, dt.date(month.year, 2, 10))
    if tet.year == month.year and tet.month == month.month:
        days = working_days(month)
        return max(0.5, (days - TET_LOST_WORKING_DAYS) / days) if days else 1.0
    previous = add_months(month, -1)
    if tet.year == previous.year and tet.month == previous.month:
        return POST_TET_FACTOR
    return 1.0


def tet_adjusted(series: pd.Series) -> tuple[pd.Series, pd.Series]:
    """Tách yếu tố Tết khỏi chuỗi để SARIMA học mùa vụ nền."""
    factors = pd.Series(
        [tet_factor(index.date()) for index in series.index],
        index=series.index,
        dtype=float,
    )
    return series / factors, factors


def connect(server: str, database: str, driver: str | None):
    import pyodbc

    available = pyodbc.drivers()
    if driver is None:
        for candidate in ("ODBC Driver 18 for SQL Server", "ODBC Driver 17 for SQL Server", "SQL Server"):
            if candidate in available:
                driver = candidate
                break
        else:
            raise SystemExit("Khong tim thay ODBC driver cho SQL Server.")
    connection_string = (
        f"DRIVER={{{driver}}};SERVER={server};DATABASE={database};"
        "Trusted_Connection=yes;TrustServerCertificate=yes;"
    )
    return pyodbc.connect(connection_string, timeout=30)


def load_from_database(connection, as_of: dt.date, history_months: int) -> list[ProductSeries]:
    query = """
        SELECT ItemId, ProductCode, ProductName, Unit, PeriodStart, GoodQuantity
        FROM dbo.vw_OutputMonthly
        WHERE PeriodStart < ?
        ORDER BY ProductCode, PeriodStart
    """
    frame = pd.read_sql(query, connection, params=[as_of])
    if frame.empty:
        raise SystemExit("Khong co du lieu san luong de du bao.")
    return build_series(frame, history_months, with_item_id=True, as_of=as_of)


def load_from_csv(path: Path, as_of: dt.date, history_months: int) -> list[ProductSeries]:
    frame = pd.read_csv(path)
    required = {"ProductCode", "ProductName", "PeriodStart", "GoodQuantity"}
    missing = required - set(frame.columns)
    if missing:
        raise SystemExit(f"CSV thieu cot: {', '.join(sorted(missing))}")
    if "Unit" not in frame.columns:
        frame["Unit"] = "kg"
    if "ItemId" not in frame.columns:
        frame["ItemId"] = None
    frame["ItemId"] = frame["ItemId"].astype("Int64")
    frame["PeriodStart"] = pd.to_datetime(frame["PeriodStart"])
    frame = frame[frame["PeriodStart"] < pd.Timestamp(as_of)]
    return build_series(frame, history_months, with_item_id=False, as_of=as_of)


def build_series(frame: pd.DataFrame, history_months: int, with_item_id: bool,
                 as_of: dt.date) -> list[ProductSeries]:
    frame = frame.copy()
    frame["PeriodStart"] = pd.to_datetime(frame["PeriodStart"])
    last_month = pd.Timestamp(add_months(as_of, -1))
    products: list[ProductSeries] = []
    for (code, name, unit), group in frame.groupby(["ProductCode", "ProductName", "Unit"], sort=True):
        series = (
            group.set_index("PeriodStart")["GoodQuantity"]
            .astype(float)
            .sort_index()
        )
        # Dự báo luôn gán nhãn từ tháng as_of, nên chuỗi phải kết thúc đúng tháng liền trước;
        # thiếu tháng cuối thì SARIMA dự báo lệch một tháng so với nhãn → bỏ qua sản phẩm.
        if series.empty or series.index.max() < last_month:
            print(f"  ! Bo qua {code}: thieu san luong thang {last_month:%m/%Y} (thang cuoi truoc as_of).")
            continue
        # Tháng thiếu ở giữa chuỗi (nếu có) được điền để SARIMA không nhận NaN;
        # dữ liệu seed hiện tại luôn đủ 24 tháng nên bước này chỉ là phòng ngừa.
        series = series.asfreq("MS").ffill()
        if series.isna().any():
            print(f"  ! Bo qua {code}: khong co du lieu san luong.")
            continue
        series = series.tail(history_months)
        if len(series) < 13:
            print(f"  ! Bo qua {code}: chi co {len(series)} thang du lieu.")
            continue
        item_id = None
        if with_item_id:
            item_id = int(group["ItemId"].iloc[0])
        products.append(ProductSeries(item_id, code, name, unit, series))
    if not products:
        raise SystemExit("Khong co san pham nao du du lieu (can toi thieu 13 thang).")
    return products


def forecast_product(product: ProductSeries, horizon: int, holdout: int, as_of: dt.date) -> ProductForecast:
    series = product.series
    adjusted, factors = tet_adjusted(series)
    used_holdout = max(1, min(holdout, len(series) - 13))
    accuracy = evaluate_holdout(series, adjusted, factors, used_holdout)
    accuracy.rolling = rolling_backtest(series, adjusted, factors, used_holdout)

    months = [add_months(as_of, index) for index in range(horizon)]
    future_factors = np.asarray([tet_factor(month) for month in months], dtype=float)
    ljung_box_p = None
    forecast_model = MODEL_NAME
    try:
        if accuracy.model == NAIVE_NAME:
            raise ValueError("fallback model")
        fitted_full = fit_sarima(adjusted)
        stats = fitted_full.get_forecast(horizon)
        adjusted_mean = np.clip(np.asarray(stats.predicted_mean, dtype=float), 0, None)
        interval = np.asarray(stats.conf_int(alpha=INTERVAL_ALPHA), dtype=float)
        mean = np.clip(adjusted_mean * future_factors, 0, None)
        lower = np.clip(interval[:, 0] * future_factors, 0, None)
        upper = np.clip(interval[:, 1] * future_factors, 0, None)
        ljung_box_p = ljung_box_pvalue(np.asarray(fitted_full.resid, dtype=float)[SARIMA_BURN_IN:])
    except Exception:
        mean = np.clip(seasonal_naive(adjusted, horizon) * future_factors, 0, None)
        lower = np.clip(mean * 0.8, 0, None)
        upper = mean * 1.2
        forecast_model = NAIVE_NAME

    model_name = forecast_model if forecast_model == accuracy.model else f"{accuracy.model}->{forecast_model}"
    return ProductForecast(
        product.item_id, product.code, product.name, product.unit, accuracy,
        months,
        [round(float(value), 4) for value in mean],
        [round(float(value), 4) for value in lower],
        [round(float(value), 4) for value in upper],
        model_name,
        None if ljung_box_p is None else round(ljung_box_p, 4),
    )


def backcast(train_adjusted: pd.Series, factors: np.ndarray, steps: int) -> Backcast:
    """SARIMA trên chuỗi đã tách Tết, kèm khoảng 80%; thiếu dữ liệu hoặc lỗi thì dùng naive ±20%."""
    try:
        if len(train_adjusted) < MIN_SARIMA_MONTHS:
            raise ValueError("not enough training months for SARIMA")
        stats = fit_sarima(train_adjusted).get_forecast(steps)
        mean = np.clip(np.asarray(stats.predicted_mean, dtype=float), 0, None) * factors
        interval = np.asarray(stats.conf_int(alpha=INTERVAL_ALPHA), dtype=float)
        return Backcast(MODEL_NAME, np.clip(mean, 0, None),
                        np.clip(interval[:, 0] * factors, 0, None),
                        np.clip(interval[:, 1] * factors, 0, None))
    except Exception:
        mean = np.clip(seasonal_naive(train_adjusted, steps) * factors, 0, None)
        return Backcast(NAIVE_NAME, mean, mean * 0.8, mean * 1.2)


def naive_backcast(train_adjusted: pd.Series, factors: np.ndarray, steps: int) -> np.ndarray:
    """Baseline seasonal-naive thuần (y cùng tháng năm trước, không drift), cùng hiệu chỉnh Tết."""
    return np.clip(seasonal_naive(train_adjusted, steps, drift=0.0) * factors, 0, None)


def evaluate_holdout(series: pd.Series, adjusted: pd.Series, factors: pd.Series, steps: int) -> Accuracy:
    train_raw = series.iloc[:-steps]
    test_factors = factors.iloc[-steps:].to_numpy(dtype=float)
    actual = series.iloc[-steps:].to_numpy(dtype=float)
    model = backcast(adjusted.iloc[:-steps], test_factors, steps)
    naive = naive_backcast(adjusted.iloc[:-steps], test_factors, steps)

    errors = actual - model.mean
    inside = (actual >= model.lower) & (actual <= model.upper)
    model_mase = mase(actual, model.mean, train_raw)
    naive_mase = mase(actual, naive, train_raw)
    return Accuracy(
        model=model.model,
        holdout=steps,
        mae=round(float(np.mean(np.abs(errors))), 4),
        mape=round(mape(actual, model.mean), 4),
        rmse=round(float(np.sqrt(np.mean(errors ** 2))), 4),
        wape=round(wape(actual, model.mean), 4),
        mase=None if model_mase is None else round(model_mase, 4),
        naive_mape=round(mape(actual, naive), 4),
        naive_wape=round(wape(actual, naive), 4),
        naive_mase=None if naive_mase is None else round(naive_mase, 4),
        coverage=round(interval_coverage(actual, model.lower, model.upper), 4),
        abs_error=float(np.sum(np.abs(errors))),
        naive_abs_error=float(np.sum(np.abs(actual - naive))),
        actual_total=float(np.sum(np.abs(actual))),
        inside_count=int(np.sum(inside)),
        rolling=[],
    )


def rolling_backtest(series: pd.Series, adjusted: pd.Series, factors: pd.Series,
                     horizon: int) -> list[RollingWindow]:
    """Rolling-origin (cửa sổ mở rộng): mỗi origin fit lại trên dữ liệu đến origin rồi dự báo tiếp."""
    windows = []
    for train_months, steps in rolling_origin_windows(len(series), horizon):
        window_factors = factors.iloc[train_months:train_months + steps].to_numpy(dtype=float)
        actual = series.iloc[train_months:train_months + steps].to_numpy(dtype=float)
        model = backcast(adjusted.iloc[:train_months], window_factors, steps)
        naive = naive_backcast(adjusted.iloc[:train_months], window_factors, steps)
        windows.append(RollingWindow(
            train_months, steps,
            float(np.sum(np.abs(actual - model.mean))),
            float(np.sum(np.abs(actual - naive))),
            float(np.sum(np.abs(actual))),
        ))
    return windows


def rolling_origin_windows(length: int, horizon: int, min_train: int = MIN_SARIMA_MONTHS,
                           min_horizon: int = MIN_ROLLING_HORIZON) -> list[tuple[int, int]]:
    """(số tháng huấn luyện, số tháng kiểm định) cho từng origin; origin cuối còn ≥ min_horizon tháng."""
    return [(train, min(horizon, length - train)) for train in range(min_train, length - min_horizon + 1)]


def mape(actual: np.ndarray, forecast: np.ndarray) -> float:
    nonzero = actual != 0
    if not nonzero.any():
        return 0.0
    return float(np.mean(np.abs((actual[nonzero] - forecast[nonzero]) / actual[nonzero])) * 100)


def wape(actual: np.ndarray, forecast: np.ndarray) -> float:
    """Sai số tuyệt đối có trọng số theo sản lượng: Σ|A − F| / Σ|A| (%)."""
    return window_wape(float(np.sum(np.abs(actual - forecast))), float(np.sum(np.abs(actual))))


def window_wape(abs_error: float, actual_total: float) -> float:
    return abs_error / actual_total * 100 if actual_total > 0 else 0.0


def mase(actual: np.ndarray, forecast: np.ndarray, train: pd.Series, season: int = SEASON) -> float | None:
    """MAE chia cho MAE in-sample của seasonal-naive (lag 12); < 1 nghĩa là tốt hơn naive."""
    values = train.to_numpy(dtype=float)
    if len(values) <= season:
        return None
    scale = float(np.mean(np.abs(values[season:] - values[:-season])))
    if scale <= 0:
        return None
    return float(np.mean(np.abs(actual - forecast)) / scale)


def interval_coverage(actual: np.ndarray, lower: np.ndarray, upper: np.ndarray) -> float:
    """Tỷ lệ (%) giá trị thực tế nằm trong khoảng dự báo."""
    if len(actual) == 0:
        return 0.0
    return float(np.mean((actual >= lower) & (actual <= upper)) * 100)


def ljung_box_pvalue(residuals: np.ndarray) -> float | None:
    """p-value Ljung-Box của phần dư; p < 0,05 gợi ý phần dư còn tự tương quan."""
    residuals = residuals[np.isfinite(residuals)]
    if len(residuals) < 6:
        return None
    lags = max(1, min(6, len(residuals) // 2))
    try:
        value = float(acorr_ljungbox(residuals, lags=[lags], return_df=True)["lb_pvalue"].iloc[0])
    except Exception:  # chẩn đoán lỗi không được làm hỏng dự báo SARIMA đã fit
        return None
    return value if math.isfinite(value) else None


def fit_sarima(series: pd.Series):
    model = SARIMAX(
        series,
        order=(0, 1, 1),
        seasonal_order=(0, 1, 1, SEASON),
        enforce_stationarity=False,
        enforce_invertibility=False,
    )
    return model.fit(disp=False, maxiter=200)


def seasonal_naive(series: pd.Series, horizon: int, drift: float = 0.005) -> np.ndarray:
    last_year = series.iloc[-SEASON:].to_numpy(dtype=float)
    values = []
    for index in range(horizon):
        base = last_year[index % len(last_year)]
        growth = 1.0 + drift * (index + 1)
        values.append(max(0.0, base * growth))
    return np.asarray(values, dtype=float)


@dataclass
class RunSummary:
    """Chỉ số cấp lần chạy. MAE/MAPE/RMSE giữ trung bình cộng như trước; WAPE, độ phủ và
    rolling-origin gộp có trọng số theo sản lượng thực tế trên mọi sản phẩm (D048)."""
    mae: float
    mape: float
    rmse: float
    wape: float
    naive_wape: float
    mase: float | None
    coverage: float
    rolling_origins: int
    rolling_mean: float | None
    rolling_min: float | None
    rolling_max: float | None
    naive_rolling_mean: float | None


def summarize(forecasts: list[ProductForecast]) -> RunSummary:
    accuracies = [forecast.accuracy for forecast in forecasts]
    actual_total = sum(item.actual_total for item in accuracies)
    points = sum(item.holdout for item in accuracies)
    mases = [item.mase for item in accuracies if item.mase is not None]

    pooled: dict[tuple[int, int], list[float]] = {}
    for item in accuracies:
        for window in item.rolling:
            totals = pooled.setdefault((window.train_months, window.steps), [0.0, 0.0, 0.0])
            totals[0] += window.abs_error
            totals[1] += window.naive_abs_error
            totals[2] += window.actual_total
    rolling = [window_wape(abs_error, actual) for abs_error, _, actual in pooled.values()]
    naive_rolling = [window_wape(naive_error, actual) for _, naive_error, actual in pooled.values()]

    return RunSummary(
        mae=round(float(np.mean([item.mae for item in accuracies])), 4),
        mape=round(float(np.mean([item.mape for item in accuracies])), 4),
        rmse=round(float(np.mean([item.rmse for item in accuracies])), 4),
        wape=round(window_wape(sum(item.abs_error for item in accuracies), actual_total), 4),
        naive_wape=round(window_wape(sum(item.naive_abs_error for item in accuracies), actual_total), 4),
        mase=round(float(np.mean(mases)), 4) if mases else None,
        coverage=round(sum(item.inside_count for item in accuracies) / points * 100, 4) if points else 0.0,
        rolling_origins=len(pooled),
        rolling_mean=round(float(np.mean(rolling)), 4) if rolling else None,
        rolling_min=round(float(np.min(rolling)), 4) if rolling else None,
        rolling_max=round(float(np.max(rolling)), 4) if rolling else None,
        naive_rolling_mean=round(float(np.mean(naive_rolling)), 4) if naive_rolling else None,
    )


def rolling_stats(accuracy: Accuracy) -> tuple[float | None, float | None, float | None, float | None]:
    """(trung bình, nhỏ nhất, lớn nhất) WAPE theo origin của SARIMA, và trung bình WAPE naive."""
    wapes = accuracy.rolling_wapes
    if not wapes:
        return None, None, None, None
    naive = [window_wape(window.naive_abs_error, window.actual_total) for window in accuracy.rolling]
    return (round(float(np.mean(wapes)), 4), round(float(np.min(wapes)), 4),
            round(float(np.max(wapes)), 4), round(float(np.mean(naive)), 4))


def fmt(value: float | None) -> str:
    return "" if value is None else f"{value:.4f}"


def write_csv(path: Path, forecasts: list[ProductForecast]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", newline="", encoding="utf-8-sig") as handle:
        writer = csv.writer(handle, delimiter=";")
        writer.writerow([
            "Model", "ProductCode", "ProductName", "ForecastMonth",
            "ForecastQuantity", "LowerBound", "UpperBound", "Mae", "Mape",
            "Wape", "Mase", "NaiveMape", "NaiveWape", "Coverage80", "RollingOrigins",
            "RollingWapeMean", "RollingWapeMin", "RollingWapeMax", "LjungBoxP",
        ])
        for forecast in forecasts:
            accuracy = forecast.accuracy
            rolling_mean, rolling_min, rolling_max, _ = rolling_stats(accuracy)
            for index, month in enumerate(forecast.months):
                writer.writerow([
                    forecast.model, forecast.code, forecast.name, month.isoformat(),
                    f"{forecast.quantities[index]:.4f}",
                    f"{forecast.lowers[index]:.4f}",
                    f"{forecast.uppers[index]:.4f}",
                    f"{forecast.mae:.4f}", f"{forecast.mape:.4f}",
                    f"{accuracy.wape:.4f}", fmt(accuracy.mase), f"{accuracy.naive_mape:.4f}",
                    f"{accuracy.naive_wape:.4f}", f"{accuracy.coverage:.4f}", len(accuracy.rolling),
                    fmt(rolling_mean), fmt(rolling_min), fmt(rolling_max), fmt(forecast.ljung_box_p),
                ])


def write_database(connection, forecasts: list[ProductForecast], args: argparse.Namespace,
                   train_from: dt.date, train_to: dt.date) -> int:
    items_without_id = [forecast.code for forecast in forecasts if forecast.item_id is None]
    if items_without_id:
        raise SystemExit(
            "Khong ghi database duoc vi thieu ItemId cho: " + ", ".join(items_without_id)
        )
    for forecast in forecasts:
        values = forecast.quantities + forecast.lowers + forecast.uppers
        if any(not math.isfinite(value) for value in values):
            raise SystemExit(f"Gia tri du bao khong hop le (NaN/Inf) cho {forecast.code}.")
    holdout_used = max(forecast.holdout for forecast in forecasts)
    summary = summarize(forecasts)
    models = {forecast.model for forecast in forecasts}
    model = models.pop() if len(models) == 1 else "Mixed(SARIMA/Naive)"
    note = (
        f"Backtest {holdout_used} tháng + rolling-origin {summary.rolling_origins} cửa sổ; "
        f"dự báo {args.horizon} tháng; lịch sử {args.history} tháng. "
        f"Hiệu chỉnh Tết: giảm {TET_LOST_WORKING_DAYS} ngày công đúng tháng Tết, "
        f"tháng sau Tết {POST_TET_FACTOR:.2f}. "
        f"MAE/MAPE/RMSE = trung bình cộng {len(forecasts)} sản phẩm; WAPE/độ phủ gộp theo sản lượng."
    )

    cursor = connection.cursor()
    cursor.execute(
        """
        INSERT INTO dbo.ForecastRuns
            (Model, TrainedAt, TrainFrom, TrainTo, HorizonMonths, HoldoutMonths,
             Mae, Mape, Rmse, ProductCount, Note,
             Wape, NaiveWape, Mase, IntervalCoverage, RollingOrigins,
             RollingWapeMean, RollingWapeMin, RollingWapeMax, NaiveRollingWapeMean)
        OUTPUT INSERTED.Id
        VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
        """,
        model, dt.datetime.now(dt.timezone.utc).replace(tzinfo=None), train_from, train_to,
        args.horizon, holdout_used, summary.mae, summary.mape, summary.rmse, len(forecasts), note,
        summary.wape, summary.naive_wape, summary.mase, summary.coverage, summary.rolling_origins,
        summary.rolling_mean, summary.rolling_min, summary.rolling_max, summary.naive_rolling_mean,
    )
    run_id = int(cursor.fetchone()[0])

    rows = []
    for forecast in forecasts:
        for index, month in enumerate(forecast.months):
            rows.append((
                run_id, forecast.item_id, month, forecast.quantities[index],
                forecast.lowers[index], forecast.uppers[index], forecast.mae, forecast.mape,
            ))
    cursor.executemany(
        """
        INSERT INTO dbo.ForecastResults
            (ForecastRunId, ItemId, ForecastMonth, ForecastQuantity, LowerBound, UpperBound, Mae, Mape)
        VALUES (?, ?, ?, ?, ?, ?, ?, ?)
        """,
        rows,
    )
    accuracy_rows = []
    for forecast in forecasts:
        accuracy = forecast.accuracy
        rolling_mean, rolling_min, rolling_max, naive_rolling_mean = rolling_stats(accuracy)
        accuracy_rows.append((
            run_id, forecast.item_id, accuracy.model, accuracy.holdout, accuracy.mae, accuracy.mape,
            accuracy.rmse, accuracy.wape, accuracy.mase, accuracy.naive_mape, accuracy.naive_wape,
            accuracy.naive_mase, accuracy.coverage, len(accuracy.rolling), rolling_mean, rolling_min,
            rolling_max, naive_rolling_mean, forecast.ljung_box_p,
        ))
    cursor.executemany(
        """
        INSERT INTO dbo.ForecastAccuracies
            (ForecastRunId, ItemId, Model, HoldoutMonths, Mae, Mape, Rmse, Wape, Mase,
             NaiveMape, NaiveWape, NaiveMase, IntervalCoverage, RollingOrigins,
             RollingWapeMean, RollingWapeMin, RollingWapeMax, NaiveRollingWapeMean, LjungBoxPValue)
        VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
        """,
        accuracy_rows,
    )
    # Giữ 20 lần chạy gần nhất để bảng không phình vô hạn.
    cursor.execute(
        """
        DELETE FROM dbo.ForecastRuns
        WHERE Id NOT IN (SELECT TOP 20 Id FROM dbo.ForecastRuns ORDER BY Id DESC)
        """
    )
    connection.commit()
    return run_id


def main() -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    args = parse_args()
    as_of = month_start(dt.date.today())
    if args.as_of:
        as_of = month_start(dt.date.fromisoformat(args.as_of))
    output = args.output or Path("artifacts") / f"forecast-{as_of:%Y%m}.csv"

    connection = None
    if args.input_csv is not None:
        print(f"Doc lich su tu {args.input_csv} ...")
        products = load_from_csv(args.input_csv, as_of, args.history)
        if not args.no_db:
            connection = connect(args.server, args.database, args.driver)
            item_map = {
                str(code): int(item_id)
                for item_id, code in connection.cursor().execute("SELECT Id, Code FROM dbo.Items").fetchall()
            }
            for product in products:
                if product.item_id is None:
                    product.item_id = item_map.get(product.code)
    else:
        print(f"Doc lich su tu {args.database} (den het {add_months(as_of, -1):%m/%Y}) ...")
        connection = connect(args.server, args.database, args.driver)
        products = load_from_database(connection, as_of, args.history)

    forecasts = []
    for product in products:
        result = forecast_product(product, args.horizon, args.holdout, as_of)
        forecasts.append(result)
        print(
            f"  {result.code:<10} {result.model:<24} MAPE {result.mape:6.2f}%  "
            f"WAPE {result.accuracy.wape:5.2f}% (naive {result.accuracy.naive_wape:5.2f}%)  "
            f"phu 80% {result.accuracy.coverage:5.1f}%  du bao {result.quantities[0]:,.0f} kg ({result.months[0]:%m/%Y})"
        )

    write_csv(output, forecasts)
    print(f"Da ghi CSV: {output} ({len(forecasts) * args.horizon} dong)")
    summary = summarize(forecasts)
    print(
        f"Tong hop: WAPE {summary.wape:.2f}% vs naive {summary.naive_wape:.2f}%; "
        f"phu khoang 80% {summary.coverage:.1f}%; rolling-origin {summary.rolling_origins} cua so "
        f"WAPE {fmt(summary.rolling_mean)} ({fmt(summary.rolling_min)}-{fmt(summary.rolling_max)})"
    )

    if connection is not None and not args.no_db:
        # Mọi chuỗi đều kết thúc ở tháng liền trước as_of; chuỗi bắt đầu sớm nhất quyết định TrainFrom.
        first = min(product.series.index.min() for product in products).date()
        last = max(product.series.index.max() for product in products).date()
        train_to = add_months(last, 1) - dt.timedelta(days=1)
        try:
            run_id = write_database(connection, forecasts, args, first, train_to)
        except Exception as error:  # bảng chưa migrate hoặc lỗi kết nối
            connection.rollback()
            raise SystemExit(
                "Khong ghi duoc database. Hay chay ung dung mot lan de migrate "
                f"ForecastRuns/ForecastResults/ForecastAccuracies, sau do thu lai. Chi tiet: {error}"
            ) from error
        print(f"Da ghi database: ForecastRun #{run_id}, {len(forecasts)} san pham x {args.horizon} thang.")
        connection.close()
    elif args.no_db:
        print("Bo qua ghi database (--no-db).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

(function () {
    'use strict';

    const { numberFormat, moneyFormat } = window.erpCore;

    function buildChartOptions(unit, horizontal) {
        const tooltipLabel = (context) => {
            const label = context.dataset?.label ? `${context.dataset.label}: ` : '';
            const value = context.parsed?.x ?? context.parsed?.y ?? context.parsed ?? 0;
            const formatted = unit === 'đ' ? `${moneyFormat.format(value)} đ` : numberFormat.format(value);
            return `${label}${formatted}`;
        };

        const valueAxis = {
            beginAtZero: true,
            border: { display: false },
            grid: { color: 'rgba(15, 43, 70, .06)', drawBorder: false },
            ticks: {
                font: { size: 10 },
                color: '#7b8fa0',
                callback: (value) => unit === 'đ'
                    ? (Math.abs(value) >= 1000000 ? `${numberFormat.format(value / 1000000)} tr` : moneyFormat.format(value))
                    : numberFormat.format(value)
            }
        };
        const categoryAxis = {
            border: { display: false },
            grid: { display: false },
            ticks: { font: { size: 10 }, color: '#607385' }
        };

        return {
            responsive: true,
            maintainAspectRatio: false,
            interaction: { mode: 'index', intersect: false },
            plugins: {
                legend: {
                    position: 'bottom',
                    labels: {
                        usePointStyle: true,
                        pointStyle: 'circle',
                        boxWidth: 7,
                        boxHeight: 7,
                        padding: 14,
                        font: { size: 11 },
                        color: '#4e6578'
                    }
                },
                tooltip: {
                    backgroundColor: 'rgba(11, 36, 57, .94)',
                    padding: 10,
                    cornerRadius: 8,
                    displayColors: true,
                    titleFont: { size: 11 },
                    bodyFont: { size: 11 },
                    callbacks: {
                        label: tooltipLabel
                    }
                }
            },
            scales: horizontal
                ? { x: valueAxis, y: categoryAxis }
                : { x: categoryAxis, y: valueAxis }
        };
    }

    window.erpCharts = {
        palette: ['#146c8a', '#178a74', '#d99a3e', '#6e4bb3', '#c0392b', '#4e6578', '#1d9c8a', '#8f6a2a'],
        barOptions(unit) {
            const options = buildChartOptions(unit, false);
            options.datasets = { bar: { maxBarThickness: 32 } };
            return options;
        },
        horizontalBarOptions(unit) {
            const options = buildChartOptions(unit, true);
            options.indexAxis = 'y';
            options.scales.y.ticks.autoSkip = false;
            options.scales.y.ticks.callback = function (value) {
                const label = this.getLabelForValue(value) ?? '';
                return label.length > 26 ? `${label.slice(0, 25)}…` : label;
            };
            return options;
        },
        lineOptions(unit) {
            const options = buildChartOptions(unit, false);
            options.elements = { line: { borderWidth: 2 } };
            return options;
        },
        doughnutOptions(unit) {
            return {
                responsive: true,
                maintainAspectRatio: false,
                cutout: '64%',
                plugins: {
                    legend: {
                        position: 'bottom',
                        labels: {
                            usePointStyle: true,
                            pointStyle: 'circle',
                            boxWidth: 8,
                            boxHeight: 8,
                            padding: 14,
                            font: { size: 11 },
                            color: '#4e6578'
                        }
                    },
                    tooltip: {
                        backgroundColor: 'rgba(11, 36, 57, .94)',
                        padding: 10,
                        cornerRadius: 8,
                        callbacks: {
                            label: (context) => {
                                const value = context.parsed ?? 0;
                                const formatted = unit === 'đ' ? `${moneyFormat.format(value)} đ` : numberFormat.format(value);
                                return `${context.label}: ${formatted}`;
                            }
                        }
                    }
                }
            };
        }
    };
})();

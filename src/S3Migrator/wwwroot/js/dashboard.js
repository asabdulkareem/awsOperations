const el = id => document.getElementById(id);

const ctx = document.getElementById('rateChart').getContext('2d');
const data = {
    labels: [],
    datasets: [{
        label: 'Approx uploads/sec (last 60s)',
        data: [],
        borderColor: 'rgb(75, 192, 192)',
        tension: 0.1
    }]
};
const chart = new Chart(ctx, { type: 'line', data });

async function poll() {
    try {
        const r = await fetch('/metrics.json', { cache: 'no-store' });
        const m = await r.json();

        el('uptime').innerText = m.uptimeSeconds;
        el('attempted').innerText = m.attempted;
        el('succeeded').innerText = m.succeeded;
        el('failed').innerText = m.failed;
        el('skipped').innerText = m.skipped;
        el('bytes').innerText = m.bytesUploaded;
        el('cps').innerText = m.currPerSecondApprox;
        el('aps').innerText = m.avgPerSecond.toFixed(2);

        const now = new Date();
        data.labels.push(now.toLocaleTimeString());
        data.datasets[0].data.push(m.currPerSecondApprox);
        if (data.labels.length > 120) { data.labels.shift(); data.datasets[0].data.shift(); }
        chart.update();
    } catch (e) {
        console.error(e);
    } finally {
        setTimeout(poll, 1000);
    }
}
poll();
// Status line do Claude Code para o Tanque: guarda, ao lado deste arquivo, só as porcentagens usadas e os horários de renovação.
const fs = require('fs'), path = require('path');
const file = path.join(__dirname, 'limites.json');

const read = text => { try { return JSON.parse(text) || {}; } catch { return {}; } };
const pick = w => w && Number.isFinite(w.used_percentage) && Number.isFinite(w.resets_at)
  ? { used_percentage: w.used_percentage, resets_at: w.resets_at } : null;
// Outro terminal aberto pode repetir um número antigo: na mesma janela, o uso só sobe.
const newer = (had, got) => !got ? had : !had || got.resets_at > had.resets_at
  || got.resets_at === had.resets_at && got.used_percentage > had.used_percentage ? got : had;

let text = '';
process.stdin.on('data', d => text += d).on('end', () => {
  let old = {};
  try { old = read(fs.readFileSync(file, 'utf8')); } catch { }
  const limits = read(text).rate_limits || {};
  const had = [pick(old.five_hour), pick(old.seven_day)];
  const now = [newer(had[0], pick(limits.five_hour)), newer(had[1], pick(limits.seven_day))];

  let failed = '';
  if (now[0] !== had[0] || now[1] !== had[1]) {
    // Grava à parte e troca, para o Tanque nunca ler pela metade.
    const temp = `${file}.${process.pid}.tmp`;
    try {
      fs.writeFileSync(temp, JSON.stringify({ utc: new Date().toISOString(), five_hour: now[0], seven_day: now[1] }));
      fs.renameSync(temp, file);
    } catch {
      failed = ' (Tanque: não salvou)';
      try { fs.unlinkSync(temp); } catch { }
    }
  }
  const left = w => Math.floor(100 - w.used_percentage + 1e-7) + '%';
  // Uma janela que já renovou não diz mais nada.
  const valid = w => w && w.resets_at * 1000 > Date.now();
  console.log(([valid(now[0]) && 'sessão ' + left(now[0]), valid(now[1]) && 'semana ' + left(now[1])].filter(Boolean).join(' · ') || 'Tanque') + failed);
});

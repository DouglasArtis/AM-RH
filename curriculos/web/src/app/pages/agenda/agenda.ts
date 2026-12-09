import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Store, dayLabel, isoNow, time } from '../../core/store';

type View = 'proximas' | 'pendentes' | 'concluidas';

@Component({
  selector: 'app-agenda',
  imports: [RouterLink],
  templateUrl: './agenda.html',
})
/** Agenda de entrevistas em três visões (próximas, sem resultado, concluídas), agrupadas por dia. */
export class Agenda {
  store = inject(Store);
  readonly time = time;
  readonly view = signal<View>('proximas');
  private readonly split = computed(() => {
    const all = this.store.interviews();
    const now = isoNow();
    return {
      proximas: all.filter((x) => x.interview.resultado === 'Aguardando' && x.interview.data >= now),
      pendentes: all.filter((x) => x.interview.resultado === 'Aguardando' && x.interview.data < now),
      concluidas: all.filter((x) => x.interview.resultado !== 'Aguardando').reverse(),
    };
  });
  readonly views = computed(() => [
    { id: 'proximas' as View, label: 'Próximas', total: this.split().proximas.length },
    { id: 'pendentes' as View, label: 'Sem resultado', total: this.split().pendentes.length },
    { id: 'concluidas' as View, label: 'Concluídas', total: this.split().concluidas.length },
  ]);
  /** Agrupa as entrevistas da visão escolhida por dia. Map guarda a ordem de inserção, então os dias saem na ordem certa. */
  readonly groups = computed(() => {
    const groups = new Map<string, ReturnType<Store['interviews']>>();
    for (const x of this.split()[this.view()]) {
      const day = x.interview.data.slice(0, 10);
      groups.set(day, [...(groups.get(day) ?? []), x]);
    }
    return [...groups].map(([day, items]) => ({ day, label: dayLabel(day), items }));
  });
}

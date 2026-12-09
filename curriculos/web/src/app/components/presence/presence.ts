import { Component, computed, inject } from '@angular/core';
import { Store } from '../../core/store';

/** Avisa quando outra pessoa está com a mesma ficha aberta. Só informa: salvar sobre uma versão antiga continua sendo recusado. */
@Component({
  selector: 'app-presence',
  templateUrl: './presence.html',
})
export class Presence {
  private store = inject(Store);
  readonly text = computed(() => {
    const names = this.store.others();
    if (names.length === 0) return '';
    if (names.length === 1) return `${names[0]} está com esta ficha aberta.`;
    if (names.length === 2) return `${names[0]} e ${names[1]} estão com esta ficha aberta.`;
    return `${names[0]}, ${names[1]} e mais ${names.length - 2} estão com esta ficha aberta.`;
  });
}

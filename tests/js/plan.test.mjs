// node --test: очередь плана обучения — текущий шаг, перемещение одной правкой, тело запроса.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { planView, orderLast, moveOrder, stepBody } from '../../src/JobTracker.Api/wwwroot/js/plan.js';

const step = (id, order, doneOn = null) => ({ id, title: id, note: '', order, createdOn: '2026-12-01', doneOn });
// a, b (пройден), c, d — очередь a → c → d
const steps = () => [step('d', 4), step('a', 1), step('b', 2, '2026-12-05'), step('c', 3)];
const queueAfter = (list, id, where) => {
  const s = list.find(x => x.id === id);
  s.order = moveOrder(list, id, where);
  return planView(list).todo.map(x => x.id);
};

test('current step is the first not done by order; done steps go apart', () => {
  const { current, todo, done } = planView(steps());

  assert.equal(current.id, 'a');
  assert.deepEqual(todo.map(x => x.id), ['a', 'c', 'd']);
  assert.deepEqual(done.map(x => x.id), ['b']);
  assert.equal(planView([step('x', 1, '2026-12-01')]).current, null);
});

test('new step goes to the end of the queue', () => {
  assert.equal(orderLast([]), 1);
  assert.equal(orderLast(steps()), 5);
});

test('moving changes only the moved step and skips done ones', () => {
  assert.deepEqual(queueAfter(steps(), 'd', 'up'), ['a', 'd', 'c']);
  assert.deepEqual(queueAfter(steps(), 'c', 'up'), ['c', 'a', 'd']);
  assert.deepEqual(queueAfter(steps(), 'a', 'down'), ['c', 'a', 'd']);
  assert.deepEqual(queueAfter(steps(), 'c', 'down'), ['a', 'd', 'c']);
  assert.deepEqual(queueAfter(steps(), 'd', 'top'), ['d', 'a', 'c']);
});

test('nowhere to move: first up / last down / unknown or done step', () => {
  assert.equal(moveOrder(steps(), 'a', 'up'), null);
  assert.equal(moveOrder(steps(), 'a', 'top'), null);
  assert.equal(moveOrder(steps(), 'd', 'down'), null);
  assert.equal(moveOrder(steps(), 'b', 'up'), null);
});

test('PUT body carries the whole state, including the day it was done', () => {
  assert.deepEqual(stepBody(step('b', 2, '2026-12-05')),
    { title: 'b', note: '', order: 2, doneOn: '2026-12-05', createdOn: '2026-12-01' });
});

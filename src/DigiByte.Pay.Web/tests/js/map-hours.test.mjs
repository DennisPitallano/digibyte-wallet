// node --test for wwwroot/js/map/hours.js (specs/048 data-model, "Hours").
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { isOpen } from '../../wwwroot/js/map/hours.js';

// 2027-06-07 is a Monday. Berlin is two hours ahead of UTC then.
const berlin = (day, time) => new Date(`2027-06-${String(6 + day).padStart(2, '0')}T${time}:00+02:00`);
const open = (hours, day, time) => isOpen(hours, 'Europe/Berlin', berlin(day, time));

test('two spans, in the time zone of the store', () => {
    const hours = { mon: ['09:00-12:00', '13:00-18:00'] };
    for (const [time, expected] of [['08:59', false], ['09:00', true], ['11:59', true], ['12:00', false], ['13:00', true], ['18:00', false]])
        assert.equal(open(hours, 1, time), expected, time);
    assert.equal(open(hours, 2, '10:00'), false);
    assert.equal(isOpen(hours, 'Asia/Tokyo', berlin(1, '02:30')), true);
});

test('past midnight belongs to the day it started, also from Sunday to Monday', () => {
    const hours = { sun: ['18:00-02:00'] };
    assert.equal(open(hours, 7, '23:30'), true);
    assert.equal(open(hours, 8, '01:59'), true);
    assert.equal(open(hours, 8, '02:00'), false);
    assert.equal(open(hours, 7, '01:00'), false);
    assert.equal(open({ mon: ['00:00-00:00'] }, 1, '23:59'), true);
    assert.equal(open({ mon: ['00:00-00:00'] }, 2, '00:00'), false);
});

test('unknown without hours or a usable time zone', () => {
    assert.equal(isOpen(null, 'Europe/Berlin'), null);
    assert.equal(isOpen({ mon: ['09:00-12:00'] }, null), null);
    assert.equal(isOpen({ mon: ['09:00-12:00'] }, 'Mars/Base'), null);
});

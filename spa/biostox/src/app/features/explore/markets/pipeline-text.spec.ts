import { testFdaDate, testStudy } from './markets.testing';
import { milestone, phasesLabel, soonestFirst, stageGroups, stageLabel } from './pipeline-text';

describe('pipeline text', () => {
  it('names stages and phases', () => {
    expect(stageLabel('PHASE3')).toBe('Phase 3');
    expect(stageLabel('EARLY_PHASE1')).toBe('Early phase 1');
    expect(stageLabel('NA')).toBe('No phase');
    expect(phasesLabel(['PHASE2', 'PHASE3'])).toBe('Phase 2/3');
    expect(phasesLabel(['PHASE1'])).toBe('Phase 1');
    expect(phasesLabel(['EARLY_PHASE1'])).toBe('Early phase 1');
    expect(phasesLabel([])).toBe('No phase');
  });

  it('groups studies by stage in their order, counting each status group', () => {
    const groups = stageGroups([
      testStudy({ id: 'a', stage: 'PHASE3' }),
      testStudy({ id: 'b', stage: 'PHASE3', statusGroup: 'completed' }),
      testStudy({ id: 'c', stage: 'PHASE1', statusGroup: 'stopped' }),
      testStudy({ id: 'd', stage: 'PHASE3', statusGroup: 'active' }),
    ]);
    expect(groups.map((g) => [g.label, g.studies.map((s) => s.id)])).toEqual([
      ['Phase 3', ['a', 'b', 'd']],
      ['Phase 1', ['c']],
    ]);
    expect(groups[0].counts.map((c) => [c.id, c.count])).toEqual([
      ['active', 2],
      ['completed', 1],
      ['stopped', 0],
      ['other', 0],
    ]);
  });

  it('takes the primary completion date first, saying what the registry says of it', () => {
    expect(
      milestone(
        testStudy({
          primaryCompletionDate: '2027-03',
          primaryCompletionDateType: 'ESTIMATED',
          completionDate: '2027-09-30',
        })
      )
    ).toEqual({ date: '2027-03', label: 'Primary completion, estimated' });
    expect(
      milestone(
        testStudy({ primaryCompletionDate: '2026-10-01', primaryCompletionDateType: 'ACTUAL' })
      )
    ).toEqual({ date: '2026-10-01', label: 'Primary completion, actual' });
    expect(milestone(testStudy({ completionDate: '2027-09-30' }))).toEqual({
      date: '2027-09-30',
      label: 'Completion',
    });
    expect(milestone(testStudy())).toBeNull();
  });

  it('says what the FDA is to do, and orders its dates among the studies’', () => {
    const decision = testFdaDate({ due: '2027-03-31' });
    const meeting = testFdaDate({ event: 'ADVISORY_COMMITTEE', due: '2027-02-01' });
    expect(milestone(decision)).toEqual({ date: '2027-03-31', label: 'FDA decision, target date' });
    expect(milestone(meeting)?.label).toBe('FDA committee meeting');
    const march = testStudy({ primaryCompletionDate: '2027-03' });
    expect(soonestFirst([testStudy(), march, decision, meeting])).toEqual([
      meeting,
      decision,
      march,
      testStudy(),
    ]);
  });
});

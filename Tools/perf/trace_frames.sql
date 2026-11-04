.mode csv
.headers on
.output OUT/t_frames.csv
with u as (select s.*, th.name tname from __intrinsic_slice s join __intrinsic_track t on s.track_id=t.id join __intrinsic_thread th on th.id=t.utid where th.upid=(select id from __intrinsic_process where name='com.SAO.CallMeMerlin' order by id desc limit 1) and th.name='UnityMain'),
mt as (select id, ts, dur from u where depth=0 and name='Main Thread'),
pl as (select id, parent_id from u where depth=1 and name='PlayerLoop'),
c as (select pl.parent_id mid, u.name, u.dur from u join pl on u.parent_id=pl.id where u.depth=2 and u.name in ('EarlyUpdate.XRUpdate','Update.ScriptRunBehaviourUpdate','PostLateUpdate.FinishFrameRendering','PostLateUpdate.PlayerSendFrameStarted','XRHandSubsystemPlayerLoopRunnerUpdateSystem','FixedUpdate.PhysicsFixedUpdate','PreLateUpdate.ParticleSystemBeginUpdateAll'))
select mt.ts, mt.dur/1e6 main_ms,
 sum(case when c.name='EarlyUpdate.XRUpdate' then c.dur end)/1e6 xr_ms,
 sum(case when c.name='Update.ScriptRunBehaviourUpdate' then c.dur end)/1e6 script_ms,
 sum(case when c.name='PostLateUpdate.FinishFrameRendering' then c.dur end)/1e6 render_ms,
 sum(case when c.name='PostLateUpdate.PlayerSendFrameStarted' then c.dur end)/1e6 sendstart_ms,
 sum(case when c.name='XRHandSubsystemPlayerLoopRunnerUpdateSystem' then c.dur end)/1e6 hands_ms,
 sum(case when c.name='FixedUpdate.PhysicsFixedUpdate' then c.dur end)/1e6 phys_ms,
 sum(case when c.name='PreLateUpdate.ParticleSystemBeginUpdateAll' then c.dur end)/1e6 ps_ms
from mt left join c on c.mid=mt.id group by mt.id order by mt.ts;
.output OUT/t_gpu.csv
select s.ts, s.dur/1e6 ms, s.name from __intrinsic_slice s join __intrinsic_track t on s.track_id=t.id join __intrinsic_thread th on th.id=t.utid where th.upid=(select id from __intrinsic_process where name='com.SAO.CallMeMerlin' order by id desc limit 1) and th.name='gpu_frame_end' and s.name like 'Fence Checker wait%' order by s.ts;
.output OUT/t_gfx.csv
select s.ts, s.dur/1e6 ms, s.name from __intrinsic_slice s join __intrinsic_track t on s.track_id=t.id join __intrinsic_thread th on th.id=t.utid where th.upid=(select id from __intrinsic_process where name='com.SAO.CallMeMerlin' order by id desc limit 1) and th.name='UnityGfxDeviceW' and s.depth<=1 and s.name in ('RenderLoop','Gfx.WaitForGfxCommandsFromMainThread','DrawTransparentObjects','DrawOpaqueObjects','XR.Display.PopulateNextFrameDesc','PlayerEndOfFrame') order by s.ts;
.output OUT/t_freq.csv
select c.ts, t.name, c.value from __intrinsic_counter c join __intrinsic_track t on c.track_id=t.id where t.type='gpu_frequency' order by c.ts;

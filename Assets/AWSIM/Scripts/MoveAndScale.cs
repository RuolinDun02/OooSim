using UnityEngine;

namespace Awsim
{
    public class MoveAndScale : MonoBehaviour
    {
        [Header("Movement")]
        public float moveSpeed = 2f;
        public float changeDirInterval = 2f;
        public float turnSpeed = 3f;
        public bool useXZPlane = true;

        [Header("Annulus Around Target")]
        public Transform target;
        public float minRadius = 3f;
        public float maxRadius = 6f;
        [Range(0f, 1f)]
        public float centerBias = 0.15f; // 用于在边界处微调方向（向内或向外）

        [Header("Scaling")]
        public float scaleStep = 0.1f;

        private Vector3 currentDir;
        private Vector3 targetDir;
        private float timer;

        void Start()
        {
            if (minRadius < 0f) minRadius = 0f;
            if (maxRadius < minRadius) maxRadius = minRadius + 0.1f;

            currentDir = GetRandomDir();
            targetDir = currentDir;

            if (target == null)
                Debug.LogWarning("[MoveAndScale] target 未设置，将使用自身位置作为中心。");
        }

        void Update()
        {
            Vector3 center = (target != null) ? target.position : transform.position;

            timer += Time.deltaTime;
            if (timer >= changeDirInterval)
            {
                targetDir = GetRandomDir();
                timer = 0f;
            }

            currentDir = Vector3.Slerp(currentDir, targetDir, 1f - Mathf.Exp(-turnSpeed * Time.deltaTime));
            currentDir.Normalize();

            Vector3 candidate = transform.position + currentDir * moveSpeed * Time.deltaTime;

            if (useXZPlane)
            {
                candidate.y = transform.position.y;
                center.y = candidate.y;
            }

            Vector3 fromCenter = candidate - center;
            float dist = fromCenter.magnitude;

            if (dist < minRadius || dist > maxRadius)
            {
                // 钳制到最近边界
                float clampedDist = Mathf.Clamp(dist, Mathf.Max(0.0001f, minRadius), maxRadius);
                Vector3 clamped = center + (dist <= 0.0001f ? GetRandomTangent(center) : fromCenter.normalized) * clampedDist;
                candidate = clamped;

                // 根据在内侧还是外侧，轻微偏置方向，避免来回撞边
                Vector3 toCenter = (center - candidate).normalized;
                if (dist < minRadius)
                {
                    // 在内侧：稍微往外
                    Vector3 outward = -toCenter;
                    currentDir = (currentDir * (1f - centerBias) + outward * centerBias).normalized;
                }
                else if (dist > maxRadius)
                {
                    // 在外侧：稍微往内
                    currentDir = (currentDir * (1f - centerBias) + toCenter * centerBias).normalized;
                }
            }

            transform.position = candidate;

            // if (currentDir.sqrMagnitude > 0.0001f)
            //     transform.rotation = Quaternion.LookRotation(currentDir, Vector3.up);

            if (Input.GetKeyDown(KeyCode.UpArrow))
                transform.localScale += Vector3.one * scaleStep;

            if (Input.GetKeyDown(KeyCode.DownArrow))
            {
                transform.localScale -= Vector3.one * scaleStep;
                transform.localScale = Vector3.Max(transform.localScale, new Vector3(0.1f, 0.1f, 0.1f));
            }
        }

        private Vector3 GetRandomDir()
        {
            if (useXZPlane)
            {
                var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f));
                if (dir.sqrMagnitude < 0.0001f) dir = Vector3.forward;
                return dir.normalized;
            }
            else
            {
                return Random.onUnitSphere;
            }
        }

        private Vector3 GetRandomTangent(Vector3 center)
        {
            // 当恰在中心或非常近时，生成一个随机切向方向，避免 NaN
            if (useXZPlane)
            {
                var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f));
                return dir.sqrMagnitude < 0.0001f ? Vector3.right : dir.normalized;
            }
            else
            {
                return Random.onUnitSphere;
            }
        }

        private void OnDrawGizmosSelected()
        {
            if (target == null) return;
            Vector3 c = target.position;
            if (useXZPlane) c.y = transform.position.y;

            if (useXZPlane)
            {
                Gizmos.color = Color.yellow;
                DrawCircle(c, minRadius, 64);
                Gizmos.color = Color.green;
                DrawCircle(c, maxRadius, 64);
            }
            else
            {
                Gizmos.color = Color.yellow;
                Gizmos.DrawWireSphere(c, minRadius);
                Gizmos.color = Color.green;
                Gizmos.DrawWireSphere(c, maxRadius);
            }
        }

        private void DrawCircle(Vector3 center, float radius, int seg)
        {
            Vector3 prev = center + new Vector3(radius, 0f, 0f);
            for (int i = 1; i <= seg; i++)
            {
                float ang = i * Mathf.PI * 2f / seg;
                Vector3 next = center + new Vector3(Mathf.Cos(ang) * radius, 0f, Mathf.Sin(ang) * radius);
                Gizmos.DrawLine(prev, next);
                prev = next;
            }
        }
    }
}

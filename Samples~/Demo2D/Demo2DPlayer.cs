using UnityEngine;

namespace LBKUnitySteamKit.Demo
{
    /// <summary>本地玩家横向移动：A / D（或左右方向键），只控制本机角色。</summary>
    public class Demo2DPlayer : MonoBehaviour
    {
        public bool isLocal = true;
        public float moveSpeed = 6f;
        public float minX = -5.3f;
        public float maxX = 5.3f;

        private Rigidbody2D m_Rb;

        private void Awake()
        {
            m_Rb = GetComponent<Rigidbody2D>();
            if (m_Rb != null)
            {
                m_Rb.freezeRotation = true;
            }
        }

        private void Update()
        {
            if (!isLocal || m_Rb == null)
            {
                return;
            }

            float horizontal = 0f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow))
            {
                horizontal -= 1f;
            }
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow))
            {
                horizontal += 1f;
            }

            m_Rb.velocity = new Vector2(horizontal * moveSpeed, m_Rb.velocity.y);

            Vector3 pos = transform.position;
            if (pos.x < minX || pos.x > maxX)
            {
                pos.x = Mathf.Clamp(pos.x, minX, maxX);
                transform.position = pos;
            }
        }
    }
}
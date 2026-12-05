PPT 실시간 자막 - 사용 안내영상 만들기

결과물: PPT자막_사용안내.mp4 (1920x1080, 약 2분, 남성 내레이션 + 자막)

다시 만드는 순서 (이 폴더에서):
  1) script.py   대본·음성 설정 수정 (VOICE, RATE, PITCH)
  2) python capture.py   앱 화면 캡처 (../index.html 기준, 설치된 Chrome 사용)
  3) python tts.py       문장별 내레이션 생성 (edge-tts, 인터넷 필요)
  4) python compose.py   장면 그림 + 음성 합성 → MP4
  5) 음량 맞추기:
     ffmpeg -i PPT자막_사용안내.mp4 -c:v copy -af loudnorm=I=-16:TP=-1.5:LRA=11 -c:a aac -b:a 160k out.mp4

필요: Python + edge-tts, Pillow, playwright / ffmpeg / Google Chrome
build/ 폴더는 중간 산출물이라 지워도 됩니다.
